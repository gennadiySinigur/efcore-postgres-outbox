using Microsoft.EntityFrameworkCore;

namespace PostgresOutbox.Internal;

internal static class OutboxModel
{
    public static void Configure(
        ModelBuilder modelBuilder,
        string schema,
        string table,
        bool excludeFromMigrations)
    {
        modelBuilder.Entity<OutboxMessage>(builder =>
        {
            builder.ToTable(table, schema, tableBuilder =>
            {
                if (excludeFromMigrations)
                {
                    tableBuilder.ExcludeFromMigrations();
                }
            });

            builder.HasKey(message => message.Id).HasName($"pk_{table}");

            // Explicit names: the table looks the same whatever naming convention the host uses.
            builder.Property(message => message.Id).HasColumnName("id").ValueGeneratedNever();
            builder.Property(message => message.EventType).HasColumnName("event_type");
            builder.Property(message => message.Payload).HasColumnName("payload").HasColumnType("jsonb");
            builder.Property(message => message.OccurredAt).HasColumnName("occurred_at");
            builder.Property(message => message.EnqueuedAt).HasColumnName("enqueued_at")
                .HasDefaultValueSql("now()");
            builder.Property(message => message.NextAttemptAt).HasColumnName("next_attempt_at");
            builder.Property(message => message.ProcessedAt).HasColumnName("processed_at");
            builder.Property(message => message.DeadAt).HasColumnName("dead_at");
            builder.Property(message => message.Attempts).HasColumnName("attempts");
            builder.Property(message => message.Error).HasColumnName("error");

            // Partial indexes: delivered rows are the vast majority, and polling must not pay for them.
            builder.HasIndex(message => new { message.OccurredAt, message.Id })
                .HasDatabaseName($"ix_{table}_pending")
                .HasFilter("processed_at IS NULL AND dead_at IS NULL");
            builder.HasIndex(message => message.Id)
                .HasDatabaseName($"ix_{table}_dead")
                .HasFilter("dead_at IS NOT NULL");
        });
    }
}
