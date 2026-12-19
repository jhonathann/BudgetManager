using System.Data;
using BudgetManager.Contracts;
using BudgetManager.Contracts.Budgeting;
using BudgetManager.Domain.Budgeting;
using BudgetManager.Domain.Refusals;
using BudgetManager.Infrastructure.Categories;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BudgetManager.Infrastructure.Budgeting;

/// <summary>
/// Budget allocations (D17, #23): each category's share of a month's income. The rules are in
/// <see cref="AllocationShares"/>; here:
/// <list type="bullet">
/// <item>Saving gives a month its own shares, replacing those it had: a row per category listed, zeros too (a category
/// left out gets 0). Nothing is written by reading a month that follows an earlier one.</item>
/// <item>Two saves of one month at once take turns (a lock per month), so the month ends with one of them whole,
/// never a mix; the later one wins, even if its form was opened before the other was saved (accepted, D17).</item>
/// <item>A save holds the categories it lists (a shared lock) until it is saved, so archiving one at the same moment
/// waits for it, or goes first and the save sees it archived.</item>
/// </list>
/// </summary>
public sealed class Allocations(BudgetDbContext db, TimeProvider time)
{
    private static readonly string MonthField = "month";
    private static readonly string SharesField = ContractJson.FieldName(nameof(AllocationsRequest.Shares));

    /// <summary>The advisory lock's first key: these locks are per month, under this key.</summary>
    private const int LockKey = 0x416C_6C6F; // "Allo"

    /// <summary>
    /// A month's shares (<paramref name="month"/> is its first day), the month they come from, and its income. The
    /// categories are the active ones in the family's order, and an archived one that still has a share.
    /// </summary>
    public async Task<AllocationMonthResponse> MonthAsync(DateOnly month, CancellationToken cancellationToken)
    {
        FirstDay(month);
        await using var snapshot = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        var (from, shares) = await InForceAsync(month, cancellationToken);
        var categories = await db.Categories.AsNoTracking().InFamilyOrder()
            .Select(c => new { c.Id, c.Name, Archived = c.ArchivedAt != null })
            .ToListAsync(cancellationToken);
        var income = await db.IncomeEntries.ReceivedIn(month).SumAsync(i => i.Amount, cancellationToken);

        return new AllocationMonthResponse(month, from, income,
        [
            .. categories
                .Select(c => new AllocationResponse(c.Id, c.Name, c.Archived, shares.GetValueOrDefault(c.Id)))
                .Where(c => !c.Archived || c.Share > 0),
        ]);
    }

    /// <summary>
    /// Saves a month's own shares (<paramref name="month"/> is its first day, from 2000 to a year ahead), replacing
    /// those it had.
    /// </summary>
    public async Task SetAsync(DateOnly month, IReadOnlyList<(Guid CategoryId, decimal Share)> shares, CancellationToken cancellationToken)
    {
        FirstDay(month);
        ArgumentNullException.ThrowIfNull(shares);
        Dates.Valid(month, DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime), MonthField);
        if (shares.Count == 0)
        {
            throw new InvalidValueException(SharesField, "List each category's share (0 for none).");
        }

        foreach (var (_, share) in shares)
        {
            AllocationShares.Valid(share, SharesField);
        }

        var ids = shares.Select(s => s.CategoryId).ToArray();
        if (ids.Distinct().Count() != ids.Length)
        {
            throw new InvalidValueException(SharesField, "List each category once.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({LockKey}, {(month.Year * 12) + month.Month})", cancellationToken);
        var archived = (await db.Database.SqlQuery<ListedCategory>(
                $"SELECT id AS \"Id\", archived_at IS NOT NULL AS \"Archived\" FROM categories WHERE id = ANY({ids}) FOR SHARE")
            .ToListAsync(cancellationToken)).ToDictionary(c => c.Id, c => c.Archived);
        if (archived.Count != ids.Length)
        {
            throw new ConflictException("A category listed isn't there any more.", SharesField);
        }

        var (_, before) = await InForceAsync(month, cancellationToken);
        if (shares.Any(s => archived[s.CategoryId] && !AllocationShares.ArchivedMayHave(s.Share, before.GetValueOrDefault(s.CategoryId))))
        {
            throw new ConflictException("An archived category keeps the share it has, or drops to 0; it can't get another one.", SharesField);
        }

        await db.BudgetAllocations.Where(a => a.Month == month).ExecuteDeleteAsync(cancellationToken);
        db.BudgetAllocations.AddRange(shares.Select(s => new BudgetAllocation { Month = month, CategoryId = s.CategoryId, Share = s.Share }));
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        finally
        {
            db.ChangeTracker.Clear(); // nothing tracked outlives the call
        }

        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>The shares in force for a month (<see cref="AllocationShares.InForce"/>), reading only the month they come from.</summary>
    private async Task<(DateOnly? From, IReadOnlyDictionary<Guid, decimal> Shares)> InForceAsync(DateOnly month, CancellationToken cancellationToken)
    {
        var saved = await db.BudgetAllocations.AsNoTracking()
            .Where(a => a.Month == db.BudgetAllocations.Where(b => b.Month <= month).Max(b => (DateOnly?)b.Month))
            .ToListAsync(cancellationToken);
        return AllocationShares.InForce(saved, month);
    }

    /// <summary>A month is passed as its first day; anything else is a mistake in the caller.</summary>
    private static void FirstDay(DateOnly month)
    {
        if (month.Day != 1)
        {
            throw new ArgumentOutOfRangeException(nameof(month), month, "A month is passed as its first day.");
        }
    }

    private sealed record ListedCategory(Guid Id, bool Archived);
}
