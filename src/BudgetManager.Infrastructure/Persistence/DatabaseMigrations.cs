using Microsoft.EntityFrameworkCore;

namespace BudgetManager.Infrastructure.Persistence;

/// <summary>
/// Applies the schema migrations, as an explicit deploy step (D20): the API never migrates on startup. EF
/// takes a lock while migrating, so two runs at once don't both apply the same migration.
/// </summary>
public sealed class DatabaseMigrations(BudgetDbContext db)
{
    /// <summary>Brings the database up to date (creating it if needed) and returns the migrations it applied.</summary>
    public async Task<IReadOnlyList<string>> ApplyAsync(CancellationToken cancellationToken)
    {
        var pending = (await db.Database.GetPendingMigrationsAsync(cancellationToken)).ToList();
        await db.Database.MigrateAsync(cancellationToken);
        return pending;
    }
}
