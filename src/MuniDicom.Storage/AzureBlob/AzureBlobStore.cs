using Azure;
using Azure.Identity;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MuniDicom.Core.Configuration;
using MuniDicom.Core.Storage;

namespace MuniDicom.Storage.AzureBlob;

/// <summary>Azure Blob Storage provider (connection string, or account URL + DefaultAzureCredential).</summary>
public sealed class AzureBlobStore : IBlobStore
{
    private readonly BlobContainerClient _container;
    private readonly AzureBlobStorageOptions _options;
    private readonly ILogger<AzureBlobStore> _logger;

    public AzureBlobStore(IOptions<MuniDicomOptions> options, ILogger<AzureBlobStore> logger)
    {
        _options = options.Value.Storage.AzureBlob;
        _logger = logger;
        if (!string.IsNullOrWhiteSpace(_options.ConnectionString))
        {
            _container = new BlobContainerClient(_options.ConnectionString, _options.ContainerName);
        }
        else if (!string.IsNullOrWhiteSpace(_options.AccountUrl))
        {
            var service = new BlobServiceClient(new Uri(_options.AccountUrl), new DefaultAzureCredential());
            _container = service.GetBlobContainerClient(_options.ContainerName);
        }
        else
        {
            throw new InvalidOperationException("MuniDicom:Storage:AzureBlob requires either ConnectionString or AccountUrl.");
        }
    }

    public string Name => "AzureBlob";

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        if (_options.CreateContainerIfMissing)
        {
            await _container.CreateIfNotExistsAsync(cancellationToken: cancellationToken);
        }

        _logger.LogInformation("Azure blob store using container {Container}", _container.Name);
    }

    public async Task PutAsync(string key, Stream content, CancellationToken cancellationToken)
    {
        BlobKeys.EnsureSafe(key);
        await _container.GetBlobClient(key).UploadAsync(content, new BlobUploadOptions
        {
            HttpHeaders = new BlobHttpHeaders { ContentType = "application/dicom" },
        }, cancellationToken);
    }

    public async Task<Stream?> OpenReadAsync(string key, CancellationToken cancellationToken)
    {
        BlobKeys.EnsureSafe(key);
        try
        {
            var response = await _container.GetBlobClient(key).DownloadStreamingAsync(cancellationToken: cancellationToken);
            return response.Value.Content;
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            return null;
        }
    }

    public async Task DeleteAsync(string key, CancellationToken cancellationToken)
    {
        BlobKeys.EnsureSafe(key);
        await _container.GetBlobClient(key).DeleteIfExistsAsync(DeleteSnapshotsOption.IncludeSnapshots, cancellationToken: cancellationToken);
    }
}
