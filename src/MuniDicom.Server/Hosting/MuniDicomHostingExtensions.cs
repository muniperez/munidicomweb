using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MuniDicom.Core.Configuration;
using MuniDicom.Core.Data;
using MuniDicom.Core.Dicom;
using MuniDicom.Core.Services;
using MuniDicom.Core.Storage;
using MuniDicom.Server.Auth;
using MuniDicom.Storage.AzureBlob;
using MuniDicom.Storage.S3;
using Npgsql;

namespace MuniDicom.Server.Hosting;

public static class MuniDicomHostingExtensions
{
    /// <summary>Registers all munidicom services. Provider choices are resolved lazily from configuration.</summary>
    public static IServiceCollection AddMuniDicom(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<MuniDicomOptions>()
            .Bind(configuration.GetSection(MuniDicomOptions.SectionName))
            .PostConfigure(o => ApplyEnvironmentFallbacks(o, configuration));

        services.AddDbContext<SqliteMuniDicomDbContext>((sp, o) => o.UseSqlite(SqliteConnectionString(sp.GetRequiredService<IOptions<MuniDicomOptions>>().Value.Database)));
        services.AddDbContext<PostgresMuniDicomDbContext>((sp, o) => o.UseNpgsql(PostgresConnectionString(sp.GetRequiredService<IOptions<MuniDicomOptions>>().Value.Database)));
        services.AddScoped<MuniDicomDbContext>(sp => IsPostgres(sp)
            ? sp.GetRequiredService<PostgresMuniDicomDbContext>()
            : sp.GetRequiredService<SqliteMuniDicomDbContext>());
        services.AddSingleton(sp => new DatabaseWriteGate(serialize: !IsPostgres(sp)));

        services.AddSingleton<IBlobStore>(sp => sp.GetRequiredService<IOptions<MuniDicomOptions>>().Value.Storage.Provider.Trim().ToLowerInvariant() switch
        {
            "filesystem" or "" => ActivatorUtilities.CreateInstance<FileSystemBlobStore>(sp),
            "azureblob" or "azure" => ActivatorUtilities.CreateInstance<AzureBlobStore>(sp),
            "s3" => ActivatorUtilities.CreateInstance<S3BlobStore>(sp),
            var other => throw new InvalidOperationException($"Unsupported MuniDicom:Storage:Provider '{other}'. Use FileSystem, AzureBlob or S3."),
        });

        services.AddSingleton<TempFiles>();
        services.AddSingleton<OperationQueue>();
        services.AddScoped<PartitionService>();
        services.AddScoped<StoreService>();
        services.AddScoped<RetrieveService>();
        services.AddScoped<QueryService>();
        services.AddScoped<DeleteService>();
        services.AddScoped<ChangeFeedService>();
        services.AddScoped<OperationService>();
        services.AddScoped<UpdateService>();
        services.AddScoped<ExtendedQueryTagService>();
        services.AddScoped<WorkitemService>();
        services.AddScoped<IOperationHandler, UpdateOperationHandler>();
        services.AddScoped<IOperationHandler, ReindexOperationHandler>();
        services.AddHostedService<OperationWorker>();

        services.AddAuthentication()
            .AddScheme<AuthenticationSchemeOptions, ApiKeyAuthenticationHandler>(ApiKeyAuthenticationHandler.SchemeName, _ => { })
            .AddJwtBearer();
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<MuniDicomOptions>>((jwt, muni) =>
            {
                var o = muni.Value.Auth.Jwt;
                jwt.Authority = o.Authority;
                jwt.Audience = o.Audience;
                jwt.RequireHttpsMetadata = o.RequireHttpsMetadata;
                jwt.MapInboundClaims = false;
                if (o.ValidAudiences.Count > 0)
                {
                    jwt.TokenValidationParameters.ValidAudiences = o.ValidAudiences;
                }

                if (o.ValidIssuers.Count > 0)
                {
                    jwt.TokenValidationParameters.ValidIssuers = o.ValidIssuers;
                }
            });
        services.AddAuthorization();
        return services;
    }

    /// <summary>Applies one-time global settings, migrations, the default partition and blob storage initialisation.</summary>
    public static async Task InitializeMuniDicomAsync(this WebApplication app)
    {
        var options = app.Services.GetRequiredService<IOptions<MuniDicomOptions>>().Value;
        AuthenticationGateMiddleware.SchemeFor(options.Auth.Mode);
        DicomIdentifierValidator.AllowLenientUids = options.Dicom.AllowLenientUids;
        DicomRuntime.EnsureInitialized(options.Dicom.EnableNativeCodecs);

        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MuniDicomDbContext>();
        if (db.Database.IsSqlite())
        {
            await db.Database.OpenConnectionAsync();
            await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;");
            await db.Database.CloseConnectionAsync();
        }

        if (options.Database.MigrateOnStartup)
        {
            await db.Database.MigrateAsync();
        }

        await scope.ServiceProvider.GetRequiredService<PartitionService>().EnsureDefaultAsync(CancellationToken.None);
        await scope.ServiceProvider.GetRequiredService<IBlobStore>().InitializeAsync(CancellationToken.None);

        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("MuniDicom");
        logger.LogInformation(
            "munidicom started: storage={Storage}, database={Database}, auth={Auth}, nativeCodecs={Codecs}",
            options.Storage.Provider, options.Database.Provider, options.Auth.Mode, DicomRuntime.NativeCodecsEnabled);
    }

    private static bool IsPostgres(IServiceProvider sp) =>
        sp.GetRequiredService<IOptions<MuniDicomOptions>>().Value.Database.Provider.Trim().ToLowerInvariant() switch
        {
            "postgres" or "postgresql" or "npgsql" => true,
            "sqlite" or "" => false,
            var other => throw new InvalidOperationException($"Unsupported MuniDicom:Database:Provider '{other}'. Use Sqlite or Postgres."),
        };

    private static string SqliteConnectionString(DatabaseOptions options)
    {
        if (!string.IsNullOrWhiteSpace(options.ConnectionString))
        {
            return options.ConnectionString;
        }

        var path = Path.GetFullPath(options.SqlitePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        return $"Data Source={path};Default Timeout=60;Pooling=True";
    }

    private static string PostgresConnectionString(DatabaseOptions options) =>
        !string.IsNullOrWhiteSpace(options.ConnectionString)
            ? options.ConnectionString
            : throw new InvalidOperationException("MuniDicom:Database:ConnectionString (or DATABASE_URL) is required for the Postgres provider.");

    private static void ApplyEnvironmentFallbacks(MuniDicomOptions options, IConfiguration configuration)
    {
        var apiKeys = configuration["MUNIDICOM_API_KEYS"];
        if (!string.IsNullOrWhiteSpace(apiKeys))
        {
            options.Auth.ApiKeys.AddRange(apiKeys.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        }

        options.Auth.ApiKeys = options.Auth.ApiKeys.Where(k => !string.IsNullOrWhiteSpace(k)).Distinct(StringComparer.Ordinal).ToList();

        var databaseUrl = configuration["DATABASE_URL"];
        if (string.IsNullOrWhiteSpace(options.Database.ConnectionString)
            && !string.IsNullOrWhiteSpace(databaseUrl)
            && options.Database.Provider.Trim().StartsWith("postgres", StringComparison.OrdinalIgnoreCase))
        {
            options.Database.ConnectionString = ConvertDatabaseUrl(databaseUrl);
        }
    }

    /// <summary>Accepts either an Npgsql connection string or a <c>postgres://user:pass@host:port/db?sslmode=require</c> URL.</summary>
    public static string ConvertDatabaseUrl(string value)
    {
        if (!value.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase) && !value.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase))
        {
            return value;
        }

        var uri = new Uri(value);
        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            Port = uri.IsDefaultPort || uri.Port <= 0 ? 5432 : uri.Port,
            Database = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/')),
        };
        var userInfo = uri.UserInfo.Split(':', 2);
        if (userInfo[0].Length > 0)
        {
            builder.Username = Uri.UnescapeDataString(userInfo[0]);
        }

        if (userInfo.Length > 1)
        {
            builder.Password = Uri.UnescapeDataString(userInfo[1]);
        }

        foreach (var pair in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = pair.Split('=', 2);
            if (kv.Length == 2 && kv[0].Equals("sslmode", StringComparison.OrdinalIgnoreCase) && Enum.TryParse<SslMode>(kv[1], true, out var mode))
            {
                builder.SslMode = mode;
            }
        }

        return builder.ConnectionString;
    }
}
