using Microsoft.EntityFrameworkCore;

namespace BudgetManager.Infrastructure.Persistence;

/// <summary>What a migration run found: what was pending, or migrations this version doesn't know.</summary>
/// <param name="Pending">Migrations not yet applied when the run started; all applied now.</param>
/// <param name="Unknown">
/// Migrations the database has but this version doesn't (it was migrated by a newer version, e.g. before a
/// rollback). When there are any, nothing was changed.
/// </param>
public sealed record MigrationResult(IReadOnlyList<string> Pending, IReadOnlyList<string> Unknown);

/// <summary>
/// Applies the schema migrations, as an explicit deploy step (D20): the API never migrates on startup. EF
/// takes a lock while migrating, so two runs at once don't both apply the same migration.
/// </summary>
public sealed class DatabaseMigrations(BudgetDbContext db)
{
    /// <summary>
    /// Brings the database up to date (creating it if needed), unless it is ahead of this version: an older
    /// version can't migrate backwards, and its API would run against a schema it doesn't match.
    /// </summary>
    public async Task<MigrationResult> ApplyAsync(CancellationToken cancellationToken)
    {
        var known = db.Database.GetMigrations().ToHashSet(StringComparer.Ordinal);
        var unknown = (await db.Database.GetAppliedMigrationsAsync(cancellationToken)).Where(m => !known.Contains(m)).ToList();
        if (unknown.Count > 0)
        {
            return new MigrationResult([], unknown);
        }

        var pending = (await db.Database.GetPendingMigrationsAsync(cancellationToken)).ToList();
        await db.Database.MigrateAsync(cancellationToken);
        return new MigrationResult(pending, []);
    }
}
