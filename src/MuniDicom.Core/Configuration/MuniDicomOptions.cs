namespace MuniDicom.Core.Configuration;

/// <summary>Root configuration bound from the <c>MuniDicom</c> configuration section.</summary>
public sealed class MuniDicomOptions
{
    public const string SectionName = "MuniDicom";

    public StorageOptions Storage { get; set; } = new();

    public DatabaseOptions Database { get; set; } = new();

    public AuthOptions Auth { get; set; } = new();

    public DicomOptions Dicom { get; set; } = new();

    public LimitsOptions Limits { get; set; } = new();

    public ServerOptions Server { get; set; } = new();
}

public sealed class StorageOptions
{
    /// <summary><c>FileSystem</c> (default), <c>AzureBlob</c> or <c>S3</c>.</summary>
    public string Provider { get; set; } = "FileSystem";

    public FileSystemStorageOptions FileSystem { get; set; } = new();

    public AzureBlobStorageOptions AzureBlob { get; set; } = new();

    public S3StorageOptions S3 { get; set; } = new();

    /// <summary>Directory used to spool uploaded parts and non-seekable blobs. Defaults to the OS temp directory.</summary>
    public string? TempPath { get; set; }
}

public sealed class FileSystemStorageOptions
{
    public string RootPath { get; set; } = "data/blobs";
}

public sealed class AzureBlobStorageOptions
{
    public string? ConnectionString { get; set; }

    /// <summary>Account (or container) URL used with DefaultAzureCredential when no connection string is set.</summary>
    public string? AccountUrl { get; set; }

    public string ContainerName { get; set; } = "munidicom";

    public bool CreateContainerIfMissing { get; set; } = true;
}

public sealed class S3StorageOptions
{
    /// <summary>Custom endpoint for S3-compatible providers (MinIO, Cloudflare R2, Hetzner, Backblaze B2...).</summary>
    public string? ServiceUrl { get; set; }

    public string? Region { get; set; }

    public string? AccessKey { get; set; }

    public string? SecretKey { get; set; }

    public string BucketName { get; set; } = "munidicom";

    public bool ForcePathStyle { get; set; }

    public bool CreateBucketIfMissing { get; set; } = true;
}

public sealed class DatabaseOptions
{
    /// <summary><c>Sqlite</c> (default) or <c>Postgres</c>.</summary>
    public string Provider { get; set; } = "Sqlite";

    /// <summary>Provider connection string. For SQLite defaults to <c>Data Source={SqlitePath}</c>.</summary>
    public string? ConnectionString { get; set; }

    public string SqlitePath { get; set; } = "data/munidicom.db";

    public bool MigrateOnStartup { get; set; } = true;
}

public sealed class AuthOptions
{
    /// <summary><c>None</c> (default), <c>ApiKey</c> or <c>Jwt</c>.</summary>
    public string Mode { get; set; } = "None";

    public List<string> ApiKeys { get; set; } = [];

    public JwtOptions Jwt { get; set; } = new();
}

public sealed class JwtOptions
{
    public string? Authority { get; set; }

    public string? Audience { get; set; }

    public List<string> ValidAudiences { get; set; } = [];

    public List<string> ValidIssuers { get; set; } = [];

    public bool RequireHttpsMetadata { get; set; } = true;
}

public sealed class DicomOptions
{
    /// <summary>When true, UIDs may also contain letters and '-' (Azure v2 behaviour). Default strict DICOM UIDs.</summary>
    public bool AllowLenientUids { get; set; }

    /// <summary>Register fo-dicom.Codecs native transcoders (JPEG, JPEG-LS, JPEG 2000, RLE) when available.</summary>
    public bool EnableNativeCodecs { get; set; } = true;

    /// <summary>Largest QIDO page size accepted via <c>limit</c>.</summary>
    public int MaxQueryLimit { get; set; } = 200;

    public int DefaultQueryLimit { get; set; } = 100;

    public int MaxStudiesPerUpdate { get; set; } = 50;
}

public sealed class LimitsOptions
{
    /// <summary>Maximum HTTP request body size in bytes (default 2 GiB).</summary>
    public long MaxRequestBodySize { get; set; } = 2L * 1024 * 1024 * 1024;
}

public sealed class ServerOptions
{
    /// <summary>Optional public base URL (scheme://host[:port]) used for RetrieveURL/href generation behind proxies.</summary>
    public string? PublicBaseUrl { get; set; }

    /// <summary>Honour X-Forwarded-* headers (enable when running behind a trusted reverse proxy).</summary>
    public bool UseForwardedHeaders { get; set; }
}
