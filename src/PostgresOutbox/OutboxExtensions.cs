using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using PostgresOutbox.Internal;

namespace PostgresOutbox;

/// <summary>Everything needed to plug the outbox into an application.</summary>
public static class OutboxExtensions
{
    /// <summary>Adds the outbox table to the model. Call it from <c>OnModelCreating</c>.</summary>
    /// <param name="modelBuilder">The model builder.</param>
    /// <param name="schema">The Postgres schema.</param>
    /// <param name="table">The table name.</param>
    /// <param name="excludeFromMigrations">
    /// <see langword="true"/> for additional contexts that write to an outbox whose table another
    /// context already creates.
    /// </param>
    /// <returns>The same builder.</returns>
    public static ModelBuilder AddOutbox(
        this ModelBuilder modelBuilder,
        string schema = "outbox",
        string table = "messages",
        bool excludeFromMigrations = false)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        OutboxModel.Configure(modelBuilder, schema, table, excludeFromMigrations);

        return modelBuilder;
    }

    /// <summary>
    /// Adds the event to the outbox. It is written by the next <c>SaveChanges</c>, in the same
    /// transaction as the business change.
    /// </summary>
    /// <param name="context">The context that makes the business change.</param>
    /// <param name="integrationEvent">The event to deliver.</param>
    public static void Enqueue(this DbContext context, IIntegrationEvent integrationEvent)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(integrationEvent);

        context.Add(OutboxMessage.From(integrationEvent));
    }

    /// <summary>Registers the dispatcher and its background service.</summary>
    /// <typeparam name="TContext">The context whose model contains the outbox table.</typeparam>
    /// <param name="services">The service collection.</param>
    /// <param name="configure">Optional settings.</param>
    /// <returns>The same collection.</returns>
    public static IServiceCollection AddPostgresOutbox<TContext>(
        this IServiceCollection services,
        Action<OutboxOptions>? configure = null)
        where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddOptions<OutboxOptions>()
            .Configure(options => configure?.Invoke(options))
            .ValidateOnStart();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IValidateOptions<OutboxOptions>, OutboxOptionsValidator>());

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IOutboxDispatcher, OutboxDispatcher<TContext>>();
        services.TryAddScoped<IDeadLetters, DeadLetters<TContext>>();
        services.AddHostedService<OutboxBackgroundService>();

        return services;
    }

    /// <summary>Registers a subscriber. An event may have any number of them.</summary>
    /// <typeparam name="TEvent">The event type.</typeparam>
    /// <typeparam name="THandler">The subscriber; created in a new scope for every message.</typeparam>
    /// <param name="services">The service collection.</param>
    /// <returns>The same collection.</returns>
    public static IServiceCollection AddIntegrationEventHandler<TEvent, THandler>(
        this IServiceCollection services)
        where TEvent : IIntegrationEvent
        where THandler : class, IIntegrationEventHandler<TEvent>
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddEnumerable(
            ServiceDescriptor.Scoped<IIntegrationEventHandler<TEvent>, THandler>());

        return services;
    }
}
