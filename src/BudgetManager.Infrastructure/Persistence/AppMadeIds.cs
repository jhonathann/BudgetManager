using BudgetManager.Domain.Refusals;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace BudgetManager.Infrastructure.Persistence;

/// <summary>
/// Rows whose id the app makes when the form opens (data-model.md, principle 2): income entries, movements, account
/// records and the savings split's calculations, which the offline outbox (D6) will replay. Sending the same row again, however late, saves nothing new: it is answered
/// with the row saved before, even if a rule a new row must meet (an active rubro, an active earner) no longer holds.
/// The service then compares the values and says what they mean. Field rules (a date's window, a note's characters)
/// still apply to a retry, before it is looked up: a rule made stricter later is checked against outbox replays too.
/// </summary>
internal static class AppMadeIds
{
    /// <summary>A new row's id is a UUID v7 made by the app; anything else is refused at <paramref name="field"/>.</summary>
    public static void RequireVersion7(Guid id, string field, string what)
    {
        if (id.Version != 7)
        {
            throw new InvalidValueException(field, $"A new {what}'s id is a UUID v7 made by the app.");
        }
    }

    /// <summary>Now, as PostgreSQL keeps it (microseconds), so a retry answers with the same values as the first save.</summary>
    public static DateTimeOffset Now(TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(time);
        var now = time.GetUtcNow();
        return now.AddTicks(-(now.Ticks % 10));
    }

    /// <summary>
    /// Inserts <paramref name="row"/> unless a row with its id is saved already. A retry gets that row back
    /// (<c>Created</c> false), and so does a save racing another with the same id; null when it was deleted between
    /// the clash and reading it back. <paramref name="checkNew"/> holds the rules only a new row must meet, and may
    /// fill the row in. The row isn't tracked after the call; a caller whose row has children (a split's parts) clears the
    /// tracker, as they are. Call it outside a transaction, or inside one: EF Core saves inside a savepoint, so
    /// after the clash the transaction is still usable for reading the row back (account records hold their account
    /// meanwhile, #178).
    /// </summary>
    /// <param name="saved">Reads the row saved under the id, untracked, or null.</param>
    public static async Task<(T? Saved, bool Created)> InsertOnceAsync<T>(
        BudgetDbContext db, T row, Func<Task<T?>> saved, Func<Task> checkNew, CancellationToken cancellationToken)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(saved);
        ArgumentNullException.ThrowIfNull(checkNew);
        if (await saved() is { } before)
        {
            return (before, false); // a retry
        }

        await checkNew();
        var primaryKey = db.Model.FindEntityType(typeof(T))!.FindPrimaryKey()!.GetName(); // as the migrations name it
        db.Add(row);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return (row, true);
        }
        catch (DbUpdateException error) when (error.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } clash && clash.ConstraintName == primaryKey)
        {
            return (await saved(), false); // saved meanwhile, by a save racing this one
        }
        finally
        {
            db.Entry(row).State = EntityState.Detached;
        }
    }
}
