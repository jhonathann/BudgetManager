using BudgetManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace BudgetManager.Infrastructure.Tests.Persistence;

public class DatabaseMigrationsTests(PostgresFixture postgres)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Applies_every_migration_to_a_new_database_once()
    {
        var connection = new NpgsqlConnectionStringBuilder(postgres.ConnectionString) { Database = $"new_{Guid.NewGuid():N}" };
        await using var db = new BudgetDbContext(BudgetDatabase.CreateOptions(connection.ConnectionString));

        var first = await new DatabaseMigrations(db).ApplyAsync(Ct);
        var second = await new DatabaseMigrations(db).ApplyAsync(Ct);

        Assert.Equal(db.Database.GetMigrations(), first);
        Assert.Empty(second);
        Assert.Empty(await db.Database.GetPendingMigrationsAsync(Ct));
    }
}
