namespace BinanceBollingerScanner;

internal static class BinanceCandleCachePolicy
{
    // Old raw cache files may contain an unfinished final candle. Do not trust
    // them merely because the requested time range is now more than three days old.
    internal static bool IsFinalSnapshot(DateTime savedUtc, long requestedEndMs, TimeSpan frame)
    {
        DateTime requestedEndUtc = DateTimeOffset.FromUnixTimeMilliseconds(requestedEndMs).UtcDateTime;
        return savedUtc >= requestedEndUtc + frame;
    }
}
