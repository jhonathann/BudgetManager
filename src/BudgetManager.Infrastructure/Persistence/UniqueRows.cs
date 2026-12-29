using BudgetManager.Domain.Refusals;
using Microsoft.EntityFrameworkCore;

namespace BudgetManager.Infrastructure.Persistence;

/// <summary>Saving a row that a unique index may refuse (a name already taken), for the services that add or rename them.</summary>
internal static class UniqueRows
{
    /// <summary>
    /// Saves <paramref name="row"/>; the database's refusal that <paramref name="taken"/> recognizes becomes
    /// <paramref name="refusal"/> (a 409). Nothing tracked outlives the call, saved or not, so a later save on the same
    /// context never retries it.
    /// </summary>
    public static async Task AddAsync(BudgetDbContext db, object row, Func<Exception?, bool> taken, Func<ConflictException> refusal, CancellationToken cancellationToken)
    {
        db.Add(row);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException error) when (taken(error.InnerException))
        {
            throw refusal();
        }
        finally
        {
            db.Entry(row).State = EntityState.Detached;
        }
    }

    /// <summary>
    /// Runs a change made in the database (an update: a rename, a restore); the refusal that <paramref name="taken"/>
    /// recognizes becomes <paramref name="refusal"/>. Returns what the change returns (the rows it changed).
    /// </summary>
    public static async Task<int> ChangeAsync(Func<Task<int>> change, Func<Exception?, bool> taken, Func<ConflictException> refusal)
    {
        try
        {
            return await change();
        }
        catch (Npgsql.PostgresException error) when (taken(error))
        {
            throw refusal();
        }
    }
}
