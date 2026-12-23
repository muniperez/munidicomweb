using Microsoft.Extensions.Options;
using MuniDicom.Core.Configuration;

namespace MuniDicom.Core.Storage;

/// <summary>Creates self-deleting temporary files used to spool uploads and non-seekable blob streams.</summary>
public sealed class TempFiles
{
    private readonly string _directory;

    public TempFiles(IOptions<MuniDicomOptions> options)
    {
        _directory = Path.GetFullPath(options.Value.Storage.TempPath ?? Path.Combine(Path.GetTempPath(), "munidicom"));
        Directory.CreateDirectory(_directory);
    }

    public FileStream Create() =>
        new(Path.Combine(_directory, Guid.NewGuid().ToString("N") + ".tmp"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920,
            FileOptions.DeleteOnClose | FileOptions.Asynchronous);

    /// <summary>Returns a seekable stream: the input itself if seekable, otherwise a spooled temp copy.</summary>
    public async Task<Stream> ToSeekableAsync(Stream stream, CancellationToken cancellationToken)
    {
        if (stream.CanSeek)
        {
            return stream;
        }

        var temp = Create();
        try
        {
            await stream.CopyToAsync(temp, cancellationToken);
            await stream.DisposeAsync();
            temp.Position = 0;
            return temp;
        }
        catch
        {
            await temp.DisposeAsync();
            throw;
        }
    }
}
