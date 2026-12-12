using Microsoft.EntityFrameworkCore;

namespace BudgetManager.Infrastructure.Tests.Persistence;

public class MigrationTests(PostgresFixture postgres)
{
    [Fact]
    public async Task All_migrations_apply_to_an_empty_database()
    {
        await using var db = postgres.CreateContext();

        var pending = await db.Database.GetPendingMigrationsAsync(TestContext.Current.CancellationToken);

        Assert.Empty(pending);
    }

    [Fact]
    public async Task Migrations_match_the_current_model()
    {
        // Fails when an entity or configuration changed without a new migration (`dotnet ef migrations add`).
        await using var db = postgres.CreateContext();

        Assert.False(db.Database.HasPendingModelChanges());
    }
}
