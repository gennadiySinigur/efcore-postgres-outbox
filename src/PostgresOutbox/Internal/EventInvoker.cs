using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;

namespace PostgresOutbox.Internal;

/// <summary>
/// Bridges an event type known only at runtime to the generic <see cref="IIntegrationEventHandler{TEvent}"/>.
/// Reflection runs once per event type.
/// </summary>
internal abstract class EventInvoker
{
    private static readonly ConcurrentDictionary<Type, EventInvoker> Cache = new();

    public static EventInvoker For(Type eventType) =>
        Cache.GetOrAdd(eventType, static type =>
            (EventInvoker)Activator.CreateInstance(typeof(EventInvoker<>).MakeGenericType(type))!);

    /// <summary>Invokes every subscriber in registration order and returns how many there were.</summary>
    public abstract Task<int> InvokeAsync(
        IServiceProvider services,
        IIntegrationEvent integrationEvent,
        CancellationToken cancellationToken);
}

internal sealed class EventInvoker<TEvent> : EventInvoker
    where TEvent : IIntegrationEvent
{
    public override async Task<int> InvokeAsync(
        IServiceProvider services,
        IIntegrationEvent integrationEvent,
        CancellationToken cancellationToken)
    {
        var count = 0;

        foreach (var handler in services.GetServices<IIntegrationEventHandler<TEvent>>())
        {
            await handler.HandleAsync((TEvent)integrationEvent, cancellationToken).ConfigureAwait(false);
            count++;
        }

        return count;
    }
}
