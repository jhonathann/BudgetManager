using BudgetManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace BudgetManager.Testing;

/// <summary>
/// One throwaway PostgreSQL container per test project, with all migrations applied. Register it in each
/// test project with <c>[assembly: AssemblyFixture(typeof(PostgresFixture))]</c>.
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:18-alpine").Build();

    public string ConnectionString => _container.GetConnectionString();

    public BudgetDbContext CreateContext() => new(BudgetDatabase.CreateOptions(ConnectionString));

    /// <summary>
    /// A new, empty, migrated database in the same container, for tests that need a clean slate
    /// (e.g. "no admin exists yet") without disturbing tests running in parallel. Its connections aren't pooled:
    /// each database would otherwise keep its own pool of idle connections after its test, and hundreds of them
    /// run out PostgreSQL's connection limit.
    /// </summary>
    public async Task<string> CreateDatabaseAsync()
    {
        var connection = new NpgsqlConnectionStringBuilder(ConnectionString) { Database = $"test_{Guid.NewGuid():N}", Pooling = false };
        await using var db = new BudgetDbContext(BudgetDatabase.CreateOptions(connection.ConnectionString));
        await db.Database.MigrateAsync();
        return connection.ConnectionString;
    }

    /// <summary>
    /// Waits until a query containing <paramref name="queryFragment"/> is blocked on a lock in the given
    /// database. Lets race tests set up an exact interleaving instead of hoping two tasks collide.
    /// </summary>
    public static async Task WaitUntilBlockedAsync(string connectionString, string queryFragment, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (true)
        {
            await using var command = new NpgsqlCommand(
                "SELECT count(*) FROM pg_stat_activity WHERE wait_event_type = 'Lock' AND datname = current_database() AND query LIKE @fragment",
                connection);
            command.Parameters.AddWithValue("fragment", $"%{queryFragment}%");
            if ((long)(await command.ExecuteScalarAsync(cancellationToken))! > 0)
            {
                return;
            }

            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException($"No query containing '{queryFragment}' became blocked.");
            }

            await Task.Delay(50, cancellationToken);
        }
    }

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        await using var db = CreateContext();
        await db.Database.MigrateAsync();
    }

    public async ValueTask DisposeAsync() => await _container.DisposeAsync();
}
