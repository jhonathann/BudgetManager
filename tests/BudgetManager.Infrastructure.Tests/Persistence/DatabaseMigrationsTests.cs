using BudgetManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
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

        Assert.Equal(db.Database.GetMigrations(), first.Pending);
        Assert.Empty(first.Unknown);
        Assert.Equal((0, 0), (second.Pending.Count, second.Unknown.Count));
        Assert.Empty(await db.Database.GetPendingMigrationsAsync(Ct));
    }

    [Fact]
    public async Task Applies_only_what_is_missing_from_a_partly_migrated_database()
    {
        var connection = new NpgsqlConnectionStringBuilder(postgres.ConnectionString) { Database = $"new_{Guid.NewGuid():N}" };
        await using var db = new BudgetDbContext(BudgetDatabase.CreateOptions(connection.ConnectionString));
        var all = db.Database.GetMigrations().ToList();
        await db.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>().MigrateAsync(all[1], cancellationToken: Ct);

        var result = await new DatabaseMigrations(db).ApplyAsync(Ct);

        Assert.Equal(all.Skip(2), result.Pending);
    }

    [Fact]
    public async Task A_database_ahead_of_this_version_is_left_alone()
    {
        // As after a rollback: a newer version applied a migration this one doesn't have.
        var database = await postgres.CreateDatabaseAsync();
        await using var db = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        await db.Database.ExecuteSqlAsync($"INSERT INTO \"__EFMigrationsHistory\" (migration_id, product_version) VALUES ('29991231000000_FromANewerVersion', '10.0.0')", Ct);
        var before = await db.Database.GetAppliedMigrationsAsync(Ct);

        var result = await new DatabaseMigrations(db).ApplyAsync(Ct);

        Assert.Equal(["29991231000000_FromANewerVersion"], result.Unknown);
        Assert.Empty(result.Pending);
        Assert.Equal(before, await db.Database.GetAppliedMigrationsAsync(Ct));
    }
}
