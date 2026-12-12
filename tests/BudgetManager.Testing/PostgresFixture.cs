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
    /// (e.g. "no admin exists yet") without disturbing tests running in parallel.
    /// </summary>
    public async Task<string> CreateDatabaseAsync()
    {
        var connection = new NpgsqlConnectionStringBuilder(ConnectionString) { Database = $"test_{Guid.NewGuid():N}" };
        await using var db = new BudgetDbContext(BudgetDatabase.CreateOptions(connection.ConnectionString));
        await db.Database.MigrateAsync();
        return connection.ConnectionString;
    }

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        await using var db = CreateContext();
        await db.Database.MigrateAsync();
    }

    public async ValueTask DisposeAsync() => await _container.DisposeAsync();
}
