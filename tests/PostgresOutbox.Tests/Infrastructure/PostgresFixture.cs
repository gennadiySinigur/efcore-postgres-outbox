using Npgsql;
using PostgresOutbox.Tests.Infrastructure;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(PostgresFixture))]

namespace PostgresOutbox.Tests.Infrastructure;

/// <summary>One Postgres container for the whole assembly and a new database for every test.</summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17-alpine").Build();

    private int _databases;

    public async ValueTask InitializeAsync() => await _container.StartAsync();

    public async ValueTask DisposeAsync() => await _container.DisposeAsync();

    public string NewDatabase() => new NpgsqlConnectionStringBuilder(_container.GetConnectionString())
    {
        // EnsureCreated creates the database itself.
        Database = $"test_{Interlocked.Increment(ref _databases)}",

        // A pool per database would keep connections open until the server runs out of them.
        Pooling = false,
    }.ConnectionString;
}
