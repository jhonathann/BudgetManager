using System.Data;
using BudgetManager.Contracts.Budgeting;
using BudgetManager.Domain.Budgeting;
using BudgetManager.Infrastructure.Categories;
using BudgetManager.Infrastructure.Movements;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BudgetManager.Infrastructure.Budgeting;

/// <summary>
/// The monthly view (#26): each top-level category's target, carry-over, spending and what is left, calculated from
/// the stored rows on every read (D17: nothing derived is stored).
/// <list type="bullet">
/// <item>The budget starts at the first month with saved shares: each category starts it with its opening balance
/// (what it had just before), and its carry-over runs month by month from there (<see cref="CarryOver"/>, D14).
/// Before that month nothing is carried; its income and movements still show on their own screens.</item>
/// <item>Each month counts the income received in it, the movements that happened in it (refunds lower what was
/// spent), and the shares in force for it (<see cref="AllocationShares.InForce"/>: its own, or the last saved before
/// it). A category with no share that month has a target of 0, so what it spends is taken from its balance.</item>
/// <item>Archived categories show while they have a balance or were spent in the month (data-model.md, decision 8).</item>
/// </list>
/// Everything is read in one snapshot, so a change saved meanwhile is either all in or all out.
/// </summary>
public sealed class MonthOverview(BudgetDbContext db)
{
    /// <summary>The month starting <paramref name="month"/>, from the start of the budget.</summary>
    public async Task<MonthOverviewResponse> MonthAsync(DateOnly month, CancellationToken cancellationToken)
    {
        MonthArguments.RequireFirstDay(month);
        await using var snapshot = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        var income = await db.IncomeEntries.ReceivedIn(month).SumAsync(i => i.Amount, cancellationToken);
        var start = await db.BudgetAllocations.MinAsync(a => (DateOnly?)a.Month, cancellationToken);
        if (start is not { } first || first > month)
        {
            return new MonthOverviewResponse(month, start, income, []);
        }

        var next = month.AddMonths(1);
        var saved = await db.BudgetAllocations.AsNoTracking().Where(a => a.Month <= month).ToListAsync(cancellationToken);
        var incomes = (await db.IncomeEntries
                .Where(i => i.ReceivedOn >= first && i.ReceivedOn < next)
                .GroupBy(i => new { i.ReceivedOn.Year, i.ReceivedOn.Month })
                .Select(g => new { g.Key.Year, g.Key.Month, Total = g.Sum(i => i.Amount) })
                .ToListAsync(cancellationToken))
            .ToDictionary(i => new DateOnly(i.Year, i.Month, 1), i => i.Total);
        var spending = (await (
                from m in db.Movements
                where m.OccurredOn >= first && m.OccurredOn < next
                join r in db.Rubros on m.RubroId equals r.Id
                group m.Amount by new { r.Concept.CategoryId, m.OccurredOn.Year, m.OccurredOn.Month } into g
                select new { g.Key.CategoryId, g.Key.Year, g.Key.Month, Total = g.Sum() })
                .ToListAsync(cancellationToken))
            .ToDictionary(s => (s.CategoryId, new DateOnly(s.Year, s.Month, 1)), s => s.Total);
        var where = await WhereSpentAsync(month, cancellationToken);
        var categories = await db.Categories.AsNoTracking().InFamilyOrder()
            .Select(c => new { c.Id, c.Name, Archived = c.ArchivedAt != null, c.OpeningBalance })
            .ToListAsync(cancellationToken);

        List<(DateOnly Month, decimal Income, IReadOnlyDictionary<Guid, decimal> Shares)> months = [];
        for (var m = first; m <= month; m = m.AddMonths(1))
        {
            months.Add((m, incomes.GetValueOrDefault(m), AllocationShares.InForce(saved, m).Shares));
        }

        var shown = categories
            .Select(c =>
            {
                var balance = CarryOver.Project(c.OpeningBalance,
                    months.Select(m => new CategoryMonthInput(m.Income, m.Shares.GetValueOrDefault(c.Id), spending.GetValueOrDefault((c.Id, m.Month)))))[^1];
                return new CategoryOverviewResponse(
                    c.Id, c.Name, c.Archived, months[^1].Shares.GetValueOrDefault(c.Id), balance.Target, balance.CarryIn, balance.Available,
                    balance.Spent, balance.Remaining, where.GetValueOrDefault(c.Id, []));
            })
            .Where(c => !c.Archived || c.Remaining != 0 || c.Concepts.Count > 0)
            .OrderBy(c => c.Archived); // stable: the family's order within each group
        return new MonthOverviewResponse(month, first, income, [.. shown]);
    }

    /// <summary>
    /// Where each category was spent in the month: its concepts and rubros with movements in it, in the family's
    /// order, by category.
    /// </summary>
    private async Task<Dictionary<Guid, IReadOnlyList<ConceptSpentResponse>>> WhereSpentAsync(DateOnly month, CancellationToken cancellationToken)
    {
        var byRubro = await db.Movements.OccurredIn(month)
            .GroupBy(m => m.RubroId)
            .Select(g => new { RubroId = g.Key, Total = g.Sum(m => m.Amount) })
            .ToDictionaryAsync(r => r.RubroId, r => r.Total, cancellationToken);
        var rubros = await db.Rubros.AsNoTracking().Where(r => byRubro.Keys.Contains(r.Id)).InFamilyOrder()
            .Select(r => new { r.Id, r.Name, r.ConceptId })
            .ToListAsync(cancellationToken);
        var conceptIds = rubros.Select(r => r.ConceptId).Distinct().ToList();
        var concepts = await db.Concepts.AsNoTracking().Where(c => conceptIds.Contains(c.Id)).InFamilyOrder()
            .Select(c => new { c.Id, c.Name, c.CategoryId })
            .ToListAsync(cancellationToken);

        return concepts
            .Select(c =>
            {
                List<RubroSpentResponse> spent = [.. rubros.Where(r => r.ConceptId == c.Id).Select(r => new RubroSpentResponse(r.Id, r.Name, byRubro[r.Id]))];
                return (c.CategoryId, Concept: new ConceptSpentResponse(c.Id, c.Name, spent.Sum(r => r.Spent), spent));
            })
            .GroupBy(c => c.CategoryId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<ConceptSpentResponse>)[.. g.Select(c => c.Concept)]);
    }
}
