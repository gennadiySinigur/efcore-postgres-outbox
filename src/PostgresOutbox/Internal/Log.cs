using Microsoft.Extensions.Logging;

namespace PostgresOutbox.Internal;

/// <summary>Identifiers and types only: a payload may hold personal data and never reaches the log.</summary>
internal static partial class Log
{
    [LoggerMessage(1, LogLevel.Debug, "Outbox pass skipped: another instance is working.")]
    public static partial void BatchSkipped(this ILogger logger);

    [LoggerMessage(2, LogLevel.Debug, "Outbox message {MessageId} of type {EventType} has no subscribers.")]
    public static partial void DeliveredWithoutSubscribers(this ILogger logger, Guid messageId, string eventType);

    [LoggerMessage(3, LogLevel.Warning, "Outbox message {MessageId} of type {EventType} failed, attempt {Attempt}.")]
    public static partial void DeliveryFailed(
        this ILogger logger, Exception exception, Guid messageId, string eventType, int attempt);

    [LoggerMessage(4, LogLevel.Error, "Outbox message {MessageId} of type {EventType} is dead after {Attempts} attempts.")]
    public static partial void MessageDead(this ILogger logger, Guid messageId, string eventType, int attempts);

    [LoggerMessage(5, LogLevel.Error, "Outbox message {MessageId} is dead: unknown event type {EventType}.")]
    public static partial void UnknownEventType(this ILogger logger, Guid messageId, string eventType);

    [LoggerMessage(6, LogLevel.Error, "Outbox pass failed.")]
    public static partial void PassFailed(this ILogger logger, Exception exception);

    [LoggerMessage(7, LogLevel.Information, "Outbox cleanup removed {Count} delivered messages.")]
    public static partial void CleanedUp(this ILogger logger, int count);
}
