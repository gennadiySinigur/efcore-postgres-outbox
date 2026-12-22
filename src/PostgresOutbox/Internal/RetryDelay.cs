namespace PostgresOutbox.Internal;

internal static class RetryDelay
{
    /// <summary>2^attempt seconds, but no more than the ceiling.</summary>
    public static TimeSpan After(int attempt, TimeSpan ceiling)
    {
        // 2^32 seconds is over a century; stopping there also keeps the shift from overflowing.
        var delay = TimeSpan.FromSeconds(1L << Math.Min(attempt, 32));

        return delay < ceiling ? delay : ceiling;
    }
}
