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
/// rubro's current place in the tree (<see cref="BudgetTree.SpentUnder"/>).</item>
/// <item>What each category had left at each month's end is the monthly view's carry-over (<see cref="CarryOver"/>,
/// D14), run from the budget's start, so it reads the months before the year too; 0 before the start.</item>
/// <item>The year lists the categories with a share or movements in it (<see cref="BudgetYears.Listed"/>), and
/// under each the concepts and rubros with movements in it, in the family's order, archived ones too.</item>
/// </list>
/// </summary>
public sealed class YearSummary(BudgetDbContext db)
{
    public async Task<YearSummaryResponse> YearAsync(int year, CancellationToken cancellationToken)
    {
        var months = Enumerable.Range(1, 12).Select(m => new DateOnly(year, m, 1)).ToList();
        await using var snapshot = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        var saved = await db.BudgetAllocations.AsNoTracking().ToListAsync(cancellationToken); // a few rows a month
        var series = BudgetMonths.Series(saved, months[^1]); // from the budget's start, for the carry-over
        var shares = series.Where(m => m.Month >= months[0]).ToDictionary(m => m.Month, m => m.Shares);
        var first = series.Count > 0 && series[0].Month < months[0] ? series[0].Month : months[0];
        var received = await db.IncomeEntries.ReceivedByMonthAsync(first, months[^1], cancellationToken);
        var income = months.Select(m => received.GetValueOrDefault(m)).ToList();
        var rows = await db.Movements.SpentByRubroAndMonthAsync(first, months[^1], cancellationToken);
        var spent = rows.Where(s => s.Month >= months[0])
            .GroupBy(s => s.RubroId)
            .ToDictionary(g => g.Key, g => g.ToDictionary(s => s.Month, s => s.Total));
        var tree = await BudgetTree.ReadAsync(db, cancellationToken);
        var byCategory = rows.GroupBy(s => (tree.CategoryOf[s.RubroId], s.Month)).ToDictionary(g => g.Key, g => g.Sum(s => s.Total));

        List<CategoryYearResponse> listed = [];
        foreach (var c in tree.ListedOrder)
        {
            var concepts = tree.SpentUnder(c.Id, spent.ContainsKey)
                .Select(k => (k.Concept, Rubros: k.Rubros.Select(r => new RubroYearResponse(r.Id, r.Name, r.Archived, TwelveMonths(spent[r.Id]))).ToList()))
                .Select(k => new ConceptYearResponse(k.Concept.Id, k.Concept.Name, k.Concept.Archived, MonthByMonthSum(k.Rubros.Select(r => r.Spent)), k.Rubros))
                .ToList();
            var categoryShares = months.Select(m => shares.TryGetValue(m, out var inForce) ? inForce.GetValueOrDefault(c.Id) : 0m).ToList();
            if (BudgetYears.Listed(categoryShares, hadMovements: concepts.Count > 0))
            {
                var balances = CarryOver.Project(c.OpeningBalance,
                    series.Select(m => new CategoryMonthInput(received.GetValueOrDefault(m.Month), m.Shares.GetValueOrDefault(c.Id), byCategory.GetValueOrDefault((c.Id, m.Month)))));
                var remaining = series.Zip(balances).ToDictionary(m => m.First.Month, m => m.Second.Remaining);
                listed.Add(new CategoryYearResponse(
                    c.Id, c.Name, c.Archived, c.Color, c.Kind,
                    [.. months.Select((_, i) => AllocationShares.Target(income[i], categoryShares[i]))],
                    MonthByMonthSum(concepts.Select(k => k.Spent)),
                    concepts,
                    [.. months.Select(m => remaining.GetValueOrDefault(m))]));
            }
        }

        return new YearSummaryResponse(year, BudgetMonths.Start(saved), income, listed);

        // The year's twelve figures, January first, from what each month with movements spent.
        IReadOnlyList<decimal> TwelveMonths(Dictionary<DateOnly, decimal> byMonth) => [.. months.Select(m => byMonth.GetValueOrDefault(m))];

        // Month by month, the sum of what each one spent.
        decimal[] MonthByMonthSum(IEnumerable<IReadOnlyList<decimal>> spentEach)
        {
            var total = new decimal[months.Count];
            foreach (var each in spentEach)
            {
                for (var i = 0; i < total.Length; i++)
                {
                    total[i] += each[i];
                }
            }

            return total;
        }
    }
}
