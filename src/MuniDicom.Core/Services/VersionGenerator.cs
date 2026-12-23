namespace MuniDicom.Core.Services;

/// <summary>Monotonic, time-based version numbers (watermarks) for stored blobs.</summary>
public static class VersionGenerator
{
    private static long _last;

    public static long Next()
    {
        while (true)
        {
            var last = Interlocked.Read(ref _last);
            var candidate = Math.Max(DateTime.UtcNow.Ticks, last + 1);
            if (Interlocked.CompareExchange(ref _last, candidate, last) == last)
            {
                return candidate;
            }
        }
    }
}
