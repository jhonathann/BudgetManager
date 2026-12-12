using BudgetManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(BudgetManager.Infrastructure.Tests.PostgresFixture))]

namespace BudgetManager.Infrastructure.Tests;

/// <summary>
/// One throwaway PostgreSQL container for the whole test run, with all migrations applied.
/// Tests isolate themselves by running inside a transaction that is rolled back.
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:18-alpine").Build();

    public string ConnectionString => _container.GetConnectionString();

    public BudgetDbContext CreateContext() => new(BudgetDatabase.CreateOptions(ConnectionString));

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        await using var db = CreateContext();
        await db.Database.MigrateAsync();
    }

    public async ValueTask DisposeAsync() => await _container.DisposeAsync();
}
