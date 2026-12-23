namespace MuniDicom.Core.Storage;

/// <summary>Pluggable object storage for original DICOM files.</summary>
public interface IBlobStore
{
    /// <summary>Short provider name used in logs and health output.</summary>
    string Name { get; }

    /// <summary>Creates containers/buckets/directories if needed. Called once at startup.</summary>
    Task InitializeAsync(CancellationToken cancellationToken);

    /// <summary>Writes (or overwrites) the object. <paramref name="content"/> is read from its current position.</summary>
    Task PutAsync(string key, Stream content, CancellationToken cancellationToken);

    /// <summary>Opens the object for reading, or returns null when it does not exist.</summary>
    Task<Stream?> OpenReadAsync(string key, CancellationToken cancellationToken);

    /// <summary>Deletes the object if it exists.</summary>
    Task DeleteAsync(string key, CancellationToken cancellationToken);
}
