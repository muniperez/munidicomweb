using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MuniDicom.Core.Configuration;

namespace MuniDicom.Core.Storage;

/// <summary>Stores blobs on a local/mounted file system. Writes are atomic (temp file + rename).</summary>
public sealed class FileSystemBlobStore : IBlobStore
{
    private readonly string _root;
    private readonly ILogger<FileSystemBlobStore> _logger;

    public FileSystemBlobStore(IOptions<MuniDicomOptions> options, ILogger<FileSystemBlobStore> logger)
    {
        _root = Path.GetFullPath(options.Value.Storage.FileSystem.RootPath);
        _logger = logger;
    }

    public string Name => "FileSystem";

    public Task InitializeAsync(CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_root);
        _logger.LogInformation("File system blob store rooted at {Root}", _root);
        return Task.CompletedTask;
    }

    public async Task PutAsync(string key, Stream content, CancellationToken cancellationToken)
    {
        var path = ResolvePath(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous))
            {
                await content.CopyToAsync(file, cancellationToken);
                await file.FlushAsync(cancellationToken);
            }

            File.Move(temp, path, overwrite: true);
        }
        catch
        {
            TryDelete(temp);
            throw;
        }
    }

    public Task<Stream?> OpenReadAsync(string key, CancellationToken cancellationToken)
    {
        var path = ResolvePath(key);
        try
        {
            Stream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
            return Task.FromResult<Stream?>(stream);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return Task.FromResult<Stream?>(null);
        }
    }

    public Task DeleteAsync(string key, CancellationToken cancellationToken)
    {
        var path = ResolvePath(key);
        TryDelete(path);
        TryPruneEmptyDirectories(Path.GetDirectoryName(path));
        return Task.CompletedTask;
    }

    internal string ResolvePath(string key)
    {
        BlobKeys.EnsureSafe(key);
        var full = Path.GetFullPath(Path.Combine(_root, key.Replace('/', Path.DirectorySeparatorChar)));
        var rootWithSeparator = _root.EndsWith(Path.DirectorySeparatorChar) ? _root : _root + Path.DirectorySeparatorChar;
        if (!full.StartsWith(rootWithSeparator, StringComparison.Ordinal))
        {
            throw new ArgumentException("Blob key resolves outside of the storage root.", nameof(key));
        }

        return full;
    }

    private void TryPruneEmptyDirectories(string? directory)
    {
        try
        {
            while (directory is not null
                && directory.Length > _root.Length
                && directory.StartsWith(_root, StringComparison.Ordinal)
                && Directory.Exists(directory)
                && !Directory.EnumerateFileSystemEntries(directory).Any())
            {
                Directory.Delete(directory);
                directory = Path.GetDirectoryName(directory);
            }
        }
        catch (IOException)
        {
            // Concurrent writers may have re-populated the directory; ignore.
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (DirectoryNotFoundException)
        {
        }
    }
}
