namespace PostgresOutbox;

/// <summary>A subscriber to an integration event. Runs after the business transaction has committed.</summary>
/// <remarks>
/// <para>
/// An exception means "not delivered": the message is retried later, for <b>every</b> subscriber
/// of the event, including those that have already succeeded.
/// </para>
/// <para>
/// A failure that no retry can fix (the entity is gone, the event is stale) should complete
/// normally, otherwise the message keeps retrying until it is dead.
/// </para>
/// </remarks>
/// <typeparam name="TEvent">The concrete event type. Subscribing to a base type does not work.</typeparam>
public interface IIntegrationEventHandler<in TEvent>
    where TEvent : IIntegrationEvent
{
    /// <summary>Handles the event.</summary>
    /// <param name="integrationEvent">The delivered event.</param>
    /// <param name="cancellationToken">Fires when the application stops.</param>
    /// <returns>A task completing when the handling is done.</returns>
    Task HandleAsync(TEvent integrationEvent, CancellationToken cancellationToken);
}
