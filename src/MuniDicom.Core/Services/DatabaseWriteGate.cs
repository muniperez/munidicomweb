namespace MuniDicom.Core.Services;

/// <summary>
/// Serialises write transactions when the database cannot handle concurrent writers well (SQLite).
/// For server databases (PostgreSQL) acquiring the gate is a no-op.
/// </summary>
public sealed class DatabaseWriteGate(bool serialize)
{
    private readonly SemaphoreSlim _semaphore = new(1, 1);

    public async Task<IDisposable> AcquireAsync(CancellationToken cancellationToken)
    {
        if (!serialize)
        {
            return NoopReleaser.Instance;
        }

        await _semaphore.WaitAsync(cancellationToken);
        return new Releaser(_semaphore);
    }

    private sealed class Releaser(SemaphoreSlim semaphore) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                semaphore.Release();
            }
        }
    }

    private sealed class NoopReleaser : IDisposable
    {
        public static readonly NoopReleaser Instance = new();

        public void Dispose()
        {
        }
    }
}
