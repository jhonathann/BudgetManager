using BudgetManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace BudgetManager.Infrastructure.Tests.Persistence;

public class MigrationTests(PostgresFixture postgres)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Migrations_match_the_current_model()
    {
        // Fails when an entity or configuration changed without a new migration (`dotnet ef migrations add`).
        await using var db = postgres.CreateContext();

        Assert.False(db.Database.HasPendingModelChanges());
    }

    [Fact]
    public async Task Migrations_roll_back_completely_and_apply_again()
    {
        // A separate database, so rolling back doesn't disturb the tests sharing the main one.
        var connection = new NpgsqlConnectionStringBuilder(postgres.ConnectionString) { Database = $"rollback_{Guid.NewGuid():N}" };
        await using var db = new BudgetDbContext(BudgetDatabase.CreateOptions(connection.ConnectionString));
        var migrator = db.GetService<IMigrator>();

        await db.Database.MigrateAsync(Ct);
        await migrator.MigrateAsync(Migration.InitialDatabase, cancellationToken: Ct); // every Down()
        var tablesAfterRollback = await CountTablesAsync(db);
        await db.Database.MigrateAsync(Ct); // every Up() again

        Assert.Equal(0, tablesAfterRollback);
        Assert.Empty(await db.Database.GetPendingMigrationsAsync(Ct));
        Assert.Equal(db.Model.GetEntityTypes().Select(e => e.GetTableName()).Distinct().Count(), await CountTablesAsync(db));
    }

    /// <summary>Application tables, excluding EF's migration history table.</summary>
    private static Task<int> CountTablesAsync(BudgetDbContext db) =>
        db.Database
            .SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM information_schema.tables WHERE table_schema = 'public' AND table_name <> '__EFMigrationsHistory'")
            .SingleAsync(Ct);
}
