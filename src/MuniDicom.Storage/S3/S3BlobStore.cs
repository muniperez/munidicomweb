using System.Net;
using Amazon;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MuniDicom.Core.Configuration;
using MuniDicom.Core.Storage;

namespace MuniDicom.Storage.S3;

/// <summary>Amazon S3 and S3-compatible providers (MinIO, Cloudflare R2, Hetzner, Backblaze B2, ...).</summary>
public sealed class S3BlobStore : IBlobStore, IDisposable
{
    private readonly AmazonS3Client _client;
    private readonly S3StorageOptions _options;
    private readonly ILogger<S3BlobStore> _logger;

    public S3BlobStore(IOptions<MuniDicomOptions> options, ILogger<S3BlobStore> logger)
    {
        _options = options.Value.Storage.S3;
        _logger = logger;
        var config = new AmazonS3Config
        {
            ForcePathStyle = _options.ForcePathStyle,
            // Only send/validate checksums when required: several S3-compatible providers reject the newer defaults.
            RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED,
            ResponseChecksumValidation = ResponseChecksumValidation.WHEN_REQUIRED,
        };
        if (!string.IsNullOrWhiteSpace(_options.ServiceUrl))
        {
            config.ServiceURL = _options.ServiceUrl;
            if (!string.IsNullOrWhiteSpace(_options.Region))
            {
                config.AuthenticationRegion = _options.Region;
            }
        }
        else if (!string.IsNullOrWhiteSpace(_options.Region))
        {
            config.RegionEndpoint = RegionEndpoint.GetBySystemName(_options.Region);
        }

        _client = !string.IsNullOrWhiteSpace(_options.AccessKey) && !string.IsNullOrWhiteSpace(_options.SecretKey)
            ? new AmazonS3Client(new BasicAWSCredentials(_options.AccessKey, _options.SecretKey), config)
            : new AmazonS3Client(config);
    }

    public string Name => "S3";

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        if (_options.CreateBucketIfMissing)
        {
            try
            {
                await _client.PutBucketAsync(new PutBucketRequest { BucketName = _options.BucketName, UseClientRegion = true }, cancellationToken);
            }
            catch (AmazonS3Exception ex) when (ex.ErrorCode is "BucketAlreadyOwnedByYou" or "BucketAlreadyExists" || ex.StatusCode == HttpStatusCode.Conflict)
            {
                // Already there.
            }
        }

        _logger.LogInformation("S3 blob store using bucket {Bucket}", _options.BucketName);
    }

    public async Task PutAsync(string key, Stream content, CancellationToken cancellationToken)
    {
        BlobKeys.EnsureSafe(key);
        await _client.PutObjectAsync(new PutObjectRequest
        {
            BucketName = _options.BucketName,
            Key = key,
            InputStream = content,
            AutoCloseStream = false,
            ContentType = "application/dicom",
        }, cancellationToken);
    }

    public async Task<Stream?> OpenReadAsync(string key, CancellationToken cancellationToken)
    {
        BlobKeys.EnsureSafe(key);
        try
        {
            var response = await _client.GetObjectAsync(_options.BucketName, key, cancellationToken);
            return new ResponseOwningStream(response);
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task DeleteAsync(string key, CancellationToken cancellationToken)
    {
        BlobKeys.EnsureSafe(key);
        await _client.DeleteObjectAsync(_options.BucketName, key, cancellationToken);
    }

    public void Dispose() => _client.Dispose();

    /// <summary>Wraps the response stream so disposing it also releases the HTTP response.</summary>
    private sealed class ResponseOwningStream(GetObjectResponse response) : Stream
    {
        private readonly Stream _inner = response.ResponseStream;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => response.ContentLength;
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => _inner.ReadAsync(buffer, cancellationToken);

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => _inner.ReadAsync(buffer, offset, count, cancellationToken);

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _inner.Dispose();
                response.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
