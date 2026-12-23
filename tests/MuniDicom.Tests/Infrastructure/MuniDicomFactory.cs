using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Health.Dicom.Client;

namespace MuniDicom.Tests.Infrastructure;

/// <summary>In-memory munidicom host with an isolated data directory (under the test output folder).</summary>
public class MuniDicomFactory : WebApplicationFactory<Program>
{
    private readonly Dictionary<string, string?> _settings;
    private readonly Action<IServiceCollection>? _configureServices;

    public MuniDicomFactory()
        : this(new Dictionary<string, string?>())
    {
    }

    protected MuniDicomFactory(IDictionary<string, string?> settings, Action<IServiceCollection>? configureServices = null)
    {
        DataDirectory = Path.Combine(AppContext.BaseDirectory, "testdata", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(DataDirectory);
        _settings = new Dictionary<string, string?>
        {
            ["MuniDicom:Storage:FileSystem:RootPath"] = Path.Combine(DataDirectory, "blobs"),
            ["MuniDicom:Storage:TempPath"] = Path.Combine(DataDirectory, "tmp"),
            ["MuniDicom:Database:SqlitePath"] = Path.Combine(DataDirectory, "munidicom.db"),
        };
        foreach (var (key, value) in settings)
        {
            _settings[key] = value;
        }

        _configureServices = configureServices;
    }

    public string DataDirectory { get; }

    public static MuniDicomFactory WithSettings(IDictionary<string, string?> settings, Action<IServiceCollection>? configureServices = null) =>
        new Custom(settings, configureServices);

    public DicomWebClient CreateDicomClient(string apiVersion = "v2") => new(CreateClient(), apiVersion);

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        foreach (var (key, value) in _settings)
        {
            builder.UseSetting(key, value);
        }

        if (_configureServices is not null)
        {
            builder.ConfigureTestServices(_configureServices);
        }
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try
            {
                Directory.Delete(DataDirectory, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private sealed class Custom(IDictionary<string, string?> settings, Action<IServiceCollection>? configureServices)
        : MuniDicomFactory(settings, configureServices);
}
