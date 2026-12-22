namespace PostgresOutbox;

/// <summary>Outbox settings. Validated when the host starts.</summary>
public sealed class OutboxOptions
{
    /// <summary>Whether this process delivers messages. Switch it off on instances that only write.</summary>
    public bool RunDispatcher { get; set; } = true;

    /// <summary>How often the dispatcher looks for new messages while the outbox is empty.</summary>
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>How many messages are read per pass.</summary>
    public int BatchSize { get; set; } = 100;

    /// <summary>How many times delivery is attempted before the message is declared dead.</summary>
    public int MaxAttempts { get; set; } = 10;

    /// <summary>The ceiling of the exponential delay between attempts (2, 4, 8... seconds).</summary>
    public TimeSpan MaxRetryDelay { get; set; } = TimeSpan.FromHours(1);

    /// <summary>How long delivered messages are kept. Zero keeps them forever; dead ones always stay.</summary>
    public TimeSpan Retention { get; set; } = TimeSpan.FromDays(30);

    /// <summary>
    /// Key of the Postgres advisory lock shared by all instances of one application. Change it only
    /// when two applications keep separate outboxes in the same database.
    /// </summary>
    public long AdvisoryLockKey { get; set; } = 0x6F7574626F78; // "outbox" in ASCII
}
