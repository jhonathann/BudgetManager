using BudgetManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BudgetManager.Infrastructure.Wealth;

/// <summary>Holding an account while something that depends on it is written (D35): its records, a rubro that feeds it (#181).</summary>
internal static class AccountHolds
{
    /// <summary>
    /// Holds an active account (FOR SHARE: an archive at the same moment waits) and says whether its return is followed;
    /// null when there is no such active account.
    /// </summary>
    public static async Task<bool?> HoldActiveAsync(BudgetDbContext db, Guid accountId, CancellationToken cancellationToken) =>
        (await db.Database.SqlQuery<bool>(
            $"SELECT follows_return AS \"Value\" FROM accounts WHERE id = {accountId} AND archived_at IS NULL FOR SHARE").ToListAsync(cancellationToken)) is [var followed]
            ? followed
            : null;
}
