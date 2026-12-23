using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MuniDicom.Core.Configuration;
using MuniDicom.Core.Storage;
using MuniDicom.Storage.AzureBlob;
using MuniDicom.Storage.S3;
using MuniDicom.Tests.Infrastructure;

namespace MuniDicom.Tests.Storage;

public sealed class FileSystemBlobStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(AppContext.BaseDirectory, "testdata", "fs-" + Guid.NewGuid().ToString("N"));

    private FileSystemBlobStore Create() =>
        new(Options.Create(new MuniDicomOptions { Storage = { FileSystem = { RootPath = _root } } }), NullLogger<FileSystemBlobStore>.Instance);

    [Fact]
    public Task SatisfiesContract() => BlobStoreContract.VerifyAsync(Create());

    [Fact]
    public async Task WritesAtomically_AndPrunesEmptyDirectories()
    {
        var store = Create();
        await store.InitializeAsync(TestContext.Current.CancellationToken);
        await store.PutAsync("p/1.2/1.3/1.4/1.dcm", new MemoryStream([1, 2, 3]), TestContext.Current.CancellationToken);
        Assert.Empty(Directory.GetFiles(_root, "*.tmp", SearchOption.AllDirectories));
        Assert.True(File.Exists(Path.Combine(_root, "p", "1.2", "1.3", "1.4", "1.dcm")));

        await store.DeleteAsync("p/1.2/1.3/1.4/1.dcm", TestContext.Current.CancellationToken);
        Assert.False(Directory.Exists(Path.Combine(_root, "p")));
        Assert.True(Directory.Exists(_root));
    }

    [Fact]
    public void RejectsPathsEscapingTheRoot()
    {
        var store = Create();
        Assert.Throws<ArgumentException>(() => store.ResolvePath("../outside.dcm"));
        Assert.Throws<ArgumentException>(() => store.ResolvePath("a/../../outside.dcm"));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }
}

public sealed class AzureBlobStoreTests(AzuriteFixture fixture) : IClassFixture<AzuriteFixture>
{
    private string ConnectionString => fixture.Require().GetConnectionString();

    [Fact]
    public Task SatisfiesContract() => BlobStoreContract.VerifyAsync(new AzureBlobStore(
        Options.Create(new MuniDicomOptions { Storage = { AzureBlob = { ConnectionString = ConnectionString, ContainerName = "contract" } } }),
        NullLogger<AzureBlobStore>.Instance));

    [Fact]
    public Task ServesDicomWebEndToEnd() => BlobStoreContract.VerifyServerAsync(new Dictionary<string, string?>
    {
        ["MuniDicom:Storage:Provider"] = "AzureBlob",
        ["MuniDicom:Storage:AzureBlob:ConnectionString"] = ConnectionString,
        ["MuniDicom:Storage:AzureBlob:ContainerName"] = "dicom-e2e",
    });
}

public sealed class S3BlobStoreTests(MinioFixture fixture) : IClassFixture<MinioFixture>
{
    private MuniDicomOptions Options(string bucket)
    {
        fixture.Require();
        return new MuniDicomOptions
        {
            Storage =
            {
                S3 =
                {
                    ServiceUrl = fixture.ServiceUrl,
                    AccessKey = MinioFixture.AccessKey,
                    SecretKey = MinioFixture.SecretKey,
                    Region = "us-east-1",
                    BucketName = bucket,
                    ForcePathStyle = true,
                },
            },
        };
    }

    [Fact]
    public Task SatisfiesContract() =>
        BlobStoreContract.VerifyAsync(new S3BlobStore(Microsoft.Extensions.Options.Options.Create(Options("contract")), NullLogger<S3BlobStore>.Instance));

    [Fact]
    public Task ServesDicomWebEndToEnd()
    {
        var s3 = Options("dicom-e2e").Storage.S3;
        return BlobStoreContract.VerifyServerAsync(new Dictionary<string, string?>
        {
            ["MuniDicom:Storage:Provider"] = "S3",
            ["MuniDicom:Storage:S3:ServiceUrl"] = s3.ServiceUrl,
            ["MuniDicom:Storage:S3:AccessKey"] = s3.AccessKey,
            ["MuniDicom:Storage:S3:SecretKey"] = s3.SecretKey,
            ["MuniDicom:Storage:S3:Region"] = s3.Region,
            ["MuniDicom:Storage:S3:BucketName"] = s3.BucketName,
            ["MuniDicom:Storage:S3:ForcePathStyle"] = "true",
        });
    }
}
