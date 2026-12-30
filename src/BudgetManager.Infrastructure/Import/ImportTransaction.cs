using BudgetManager.Domain.Refusals;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace BudgetManager.Infrastructure.Import;

/// <summary>The active members, by the names a file and the admin tool give them (exactly as the app has them), and the one the import is logged by.</summary>
internal sealed record ImportMembers(IReadOnlyDictionary<string, Guid> Active, string LoggedByName, Guid LoggedBy)
{
    /// <summary>The active member with this name, or a refusal at the field.</summary>
    public static Guid Named(IReadOnlyDictionary<string, Guid> active, string name, string field) =>
        active.TryGetValue(name, out var id) ? id : throw new InvalidValueException(field, $"No active member is named '{name}'.");

    /// <summary>The active member with this name (none for a null one), or a refusal at the field.</summary>
    public Guid? IdOrNone(string? name, string field) => name is null ? null : Named(Active, name, field);
}

/// <summary>
/// What every import shares (#27, #182): one transaction, so it all goes in or nothing does. While it runs, nothing else
/// can write to the tables it locks, nor change a member (reads go on), so what it checked still holds when it saves. It
/// waits at most 5 seconds for each lock; that, or a deadlock with an edit in the app at the same moment, is refused as
/// "busy, run it again". A dry run does everything, then rolls back.
/// </summary>
internal static class ImportTransaction
{
    /// <summary>Where a refusal about the member it's logged by points: the admin tool's option.</summary>
    private const string LoggedByField = "--by";

    /// <param name="db">The database.</param>
    /// <param name="lockTables">The statement that locks the tables the import writes to (members are locked before it, always).</param>
    /// <param name="loggedBy">The name of the active member it is logged by.</param>
    /// <param name="dryRun">Whether to roll back at the end.</param>
    /// <param name="work">The checks against the database and the saves.</param>
    /// <param name="cancellationToken">Cancels it, saving nothing.</param>
    public static async Task<T> RunAsync<T>(
        BudgetDbContext db, FormattableString lockTables, string? loggedBy, bool dryRun, Func<ImportMembers, Task<T>> work, CancellationToken cancellationToken)
    {
        var byName = Names.Valid(loggedBy, LoggedByField, "member name");
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            await db.Database.ExecuteSqlAsync($"SET LOCAL lock_timeout = '5s'", cancellationToken);
            await db.Database.ExecuteSqlAsync($"LOCK TABLE members IN SHARE MODE", cancellationToken);
            await db.Database.ExecuteSqlAsync(lockTables, cancellationToken);

            var active = await db.Members.AsNoTracking().Where(m => m.DeactivatedAt == null)
                .ToDictionaryAsync(m => m.DisplayName, m => m.Id, StringComparer.Ordinal, cancellationToken);
            var result = await work(new ImportMembers(active, byName, ImportMembers.Named(active, byName, LoggedByField)));
            if (!dryRun)
            {
                await transaction.CommitAsync(cancellationToken);
            }

            return result;
        }
        catch (Exception exception) when (Failure(exception) is { SqlState: PostgresErrorCodes.LockNotAvailable or PostgresErrorCodes.DeadlockDetected } busy)
        {
            throw new ConflictException("The app was busy (someone was saving at that moment), so nothing could be imported. Run it again.", inner: busy);
        }
        finally
        {
            db.ChangeTracker.Clear(); // nothing tracked outlives the call; a dry run's transaction rolls back when disposed
        }
    }

    /// <summary>The failure PostgreSQL reported, directly or wrapped (by EF Core's save, and its execution strategy around it).</summary>
    public static PostgresException? Failure(Exception? exception) => exception switch
    {
        null => null,
        PostgresException failure => failure,
        _ => Failure(exception.InnerException),
    };
}
