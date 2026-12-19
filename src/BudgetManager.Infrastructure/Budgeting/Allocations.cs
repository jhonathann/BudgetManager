using System.Data;
using BudgetManager.Contracts;
using BudgetManager.Contracts.Budgeting;
using BudgetManager.Domain.Budgeting;
using BudgetManager.Domain.Refusals;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BudgetManager.Infrastructure.Budgeting;

/// <summary>
/// Budget allocations (D17, #23): each category's share of a month's income.
/// <list type="bullet">
/// <item>A month saved has its own shares (a row per category it listed, zeros too). A month never saved follows the
/// last saved month before it, so a new month starts as a copy of the previous plan without anything being written;
/// changing an old month also changes the later months that were never saved.</item>
/// <item>Saving replaces the month's own shares, all at once. Two saves of one month at once take turns (a lock per
/// month), so the month ends with one of them whole, never a mix.</item>
/// <item>The shares should add up to 1; the screen warns until they do, nothing refuses it.</item>
/// <item>An archived category may keep the share it has in that month, but not get another one (as an income entry's
/// earner: its past stays as it was).</item>
/// </list>
/// </summary>
public sealed class Allocations(BudgetDbContext db)
{
    private static readonly string SharesField = ContractJson.FieldName(nameof(AllocationsRequest.Shares));

    /// <summary>The advisory lock's first key: these locks are per month, under this key.</summary>
    private const int LockKey = 0x416C_6C6F; // "Allo"

    /// <summary>A month's shares (<paramref name="month"/> is its first day), the month they come from, and its income.</summary>
    public async Task<AllocationMonthResponse> MonthAsync(DateOnly month, CancellationToken cancellationToken)
    {
        await using var snapshot = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        var (from, shares) = await InForceAsync(month, cancellationToken);
        var categories = await db.Categories.AsNoTracking()
            .OrderBy(c => c.SortOrder).ThenBy(c => c.Name).ThenBy(c => c.Id)
            .Select(c => new { c.Id, c.Name, Archived = c.ArchivedAt != null })
            .ToListAsync(cancellationToken);
        var next = month.AddMonths(1);
        var income = await db.IncomeEntries.Where(i => i.ReceivedOn >= month && i.ReceivedOn < next).SumAsync(i => i.Amount, cancellationToken);

        return new AllocationMonthResponse(month, from, income,
        [
            .. categories
                .Select(c => new AllocationResponse(c.Id, c.Name, c.Archived, shares.GetValueOrDefault(c.Id)))
                .Where(c => !c.Archived || c.Share > 0),
        ]);
    }

    /// <summary>Saves a month's own shares (<paramref name="month"/> is its first day), replacing those it had.</summary>
    public async Task SetAsync(DateOnly month, IReadOnlyList<(Guid CategoryId, decimal Share)> shares, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(shares);
        if (shares.Count == 0)
        {
            throw new InvalidValueException(SharesField, "List each category's share (0 for none).");
        }

        foreach (var (_, share) in shares)
        {
            Shares.Valid(share, SharesField);
        }

        var ids = shares.Select(s => s.CategoryId).ToList();
        if (ids.Distinct().Count() != ids.Count)
        {
            throw new InvalidValueException(SharesField, "List each category once.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({LockKey}, {(month.Year * 12) + month.Month})", cancellationToken);
        var archived = await db.Categories.Where(c => ids.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => c.ArchivedAt != null, cancellationToken);
        if (archived.Count != ids.Count)
        {
            throw new ConflictException("A category listed isn't there any more.", SharesField);
        }

        var (_, before) = await InForceAsync(month, cancellationToken);
        if (shares.Any(s => archived[s.CategoryId] && s.Share != before.GetValueOrDefault(s.CategoryId)))
        {
            throw new ConflictException("An archived category keeps the share it has; it can't get another one.", SharesField);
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

    /// <summary>The shares in force for a month: its own, or the last saved month's before it; and that month (null: none).</summary>
    private async Task<(DateOnly? From, Dictionary<Guid, decimal> Shares)> InForceAsync(DateOnly month, CancellationToken cancellationToken)
    {
        var from = await db.BudgetAllocations.Where(a => a.Month <= month).MaxAsync(a => (DateOnly?)a.Month, cancellationToken);
        var shares = await db.BudgetAllocations.AsNoTracking().Where(a => a.Month == from)
            .ToDictionaryAsync(a => a.CategoryId, a => a.Share, cancellationToken);
        return (from, shares);
    }
}
