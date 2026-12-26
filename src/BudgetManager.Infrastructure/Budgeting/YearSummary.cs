using System.Data;
using BudgetManager.Contracts.Budgeting;
using BudgetManager.Domain.Budgeting;
using BudgetManager.Infrastructure.Movements;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BudgetManager.Infrastructure.Budgeting;

/// <summary>
/// «Resumen»'s year view (D34, #153): a year's income, targets and spending month by month, calculated from the stored
/// rows on every read (D17), in one snapshot, one query per kind of row, as the monthly view is (<see cref="MonthOverview"/>):
/// <list type="bullet">
/// <item>A month's target is its income × the share in force (<see cref="BudgetMonths.Series"/>,
/// <see cref="AllocationShares.Target"/>), without what was carried from before; the months before the budget starts
/// have none.</item>
/// <item>Spending counts every month of the year, the ones before the budget starts too, net of refunds, by each
/// rubro's current place in the tree (data-model.md, decision 2).</item>
/// <item>The year lists the categories with a share or movements in it (<see cref="BudgetYears.Listed"/>), and
/// under each the rubros with movements in it, in the family's order.</item>
/// </list>
/// </summary>
public sealed class YearSummary(BudgetDbContext db)
{
    public async Task<YearSummaryResponse> YearAsync(int year, CancellationToken cancellationToken)
    {
        var months = Enumerable.Range(1, 12).Select(m => new DateOnly(year, m, 1)).ToList();
        await using var snapshot = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        var saved = await db.BudgetAllocations.AsNoTracking().ToListAsync(cancellationToken); // a few rows a month
        var shares = BudgetMonths.Series(saved, months[^1]).Where(m => m.Month >= months[0]).ToDictionary(m => m.Month, m => m.Shares);
        var received = (await db.IncomeEntries.ReceivedFrom(months[0], months[^1])
                .GroupBy(i => i.ReceivedOn.Month)
                .Select(g => new { Month = g.Key, Total = g.Sum(i => i.Amount) })
                .ToListAsync(cancellationToken))
            .ToDictionary(i => i.Month, i => i.Total);
        var income = months.Select(m => received.GetValueOrDefault(m.Month)).ToList();
        var spent = (await db.Movements.OccurredFrom(months[0], months[^1])
                .GroupBy(m => new { m.RubroId, m.OccurredOn.Month })
                .Select(g => new { g.Key.RubroId, g.Key.Month, Total = g.Sum(m => m.Amount) })
                .ToListAsync(cancellationToken))
            .GroupBy(s => s.RubroId)
            .ToDictionary(g => g.Key, g => g.ToDictionary(s => s.Month, s => s.Total));
        var tree = await BudgetTree.ReadAsync(db, cancellationToken);

        List<CategoryYearResponse> listed = [];
        foreach (var c in tree.Categories.OrderBy(c => c.Archived)) // stable: the family's order within each group
        {
            var rubros = tree.Concepts.Where(k => k.ParentId == c.Id)
                .SelectMany(k => tree.Rubros.Where(r => r.ParentId == k.Id && spent.ContainsKey(r.Id)).Select(r => (Rubro: r, Concept: k.Name, Months: spent[r.Id])))
                .ToList();
            var categoryShares = months.Select(m => shares.TryGetValue(m, out var inForce) ? inForce.GetValueOrDefault(c.Id) : 0m).ToList();
            var hadMovements = months.Select(m => rubros.Any(r => r.Months.ContainsKey(m.Month))).ToList();
            if (BudgetYears.Listed(categoryShares.Zip(hadMovements)))
            {
                listed.Add(new CategoryYearResponse(
                    c.Id, c.Name, c.Archived, c.Color, c.Kind,
                    [.. months.Select((_, i) => AllocationShares.Target(income[i], categoryShares[i]))],
                    [.. months.Select(m => rubros.Sum(r => r.Months.GetValueOrDefault(m.Month)))],
                    [.. rubros.Select(r => new RubroYearResponse(r.Rubro.Id, r.Rubro.Name, r.Concept, [.. months.Select(m => r.Months.GetValueOrDefault(m.Month))]))]));
            }
        }

        return new YearSummaryResponse(year, BudgetMonths.Start(saved), income, listed);
    }
}
