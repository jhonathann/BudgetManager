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
/// the stored rows on every read (D17: nothing derived is stored). The rules are in Domain: where the budget starts
/// and the shares in force each month (<see cref="BudgetMonths"/>), the carry-over (<see cref="CarryOver"/>, D14),
/// and which categories a month lists (<see cref="BudgetMonths.Listed"/>). Here the rows are read, one query per kind
/// of row, in one snapshot (a change saved meanwhile is either all in or all out):
/// <list type="bullet">
/// <item>Each month counts the income received in it and the movements that happened in it (refunds lower what was
/// spent), by the rubro's current place in the tree: moving a concept or rubro moves what it spent, and so the
/// carried balance, to its new category (data-model.md, decision 2).</item>
/// </list>
/// </summary>
public sealed class MonthOverview(BudgetDbContext db)
{
    /// <summary>The month starting <paramref name="month"/>, from the start of the budget.</summary>
    public async Task<MonthOverviewResponse> MonthAsync(DateOnly month, CancellationToken cancellationToken)
    {
        MonthArguments.RequireFirstDay(month);
        await using var snapshot = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        var saved = await db.BudgetAllocations.AsNoTracking().ToListAsync(cancellationToken); // a few rows a month
        var series = BudgetMonths.Series(saved, month);
        var first = series.Count > 0 ? series[0].Month : month;
        var incomes = (await db.IncomeEntries.ReceivedFrom(first, month)
                .GroupBy(i => new { i.ReceivedOn.Year, i.ReceivedOn.Month })
                .Select(g => new { g.Key.Year, g.Key.Month, Total = g.Sum(i => i.Amount) })
                .ToListAsync(cancellationToken))
            .ToDictionary(i => FirstDay(i.Year, i.Month), i => i.Total);
        var income = incomes.GetValueOrDefault(month);
        if (series.Count == 0)
        {
            return new MonthOverviewResponse(month, BudgetMonths.Start(saved), income, []);
        }

        var spent = (await db.Movements.OccurredFrom(first, month)
                .GroupBy(m => new { m.RubroId, m.OccurredOn.Year, m.OccurredOn.Month })
                .Select(g => new { g.Key.RubroId, g.Key.Year, g.Key.Month, Total = g.Sum(m => m.Amount) })
                .ToListAsync(cancellationToken))
            .Select(s => (s.RubroId, Month: FirstDay(s.Year, s.Month), s.Total))
            .ToList();
        var tree = await TreeAsync(cancellationToken);
        var byCategory = spent
            .GroupBy(s => (tree.CategoryOf[s.RubroId], s.Month))
            .ToDictionary(g => g.Key, g => g.Sum(s => s.Total));
        var where = WhereSpent(tree, spent.Where(s => s.Month == month).ToDictionary(s => s.RubroId, s => s.Total));

        var shares = series[^1].Shares;
        List<CategoryOverviewResponse> listed = [];
        foreach (var c in tree.Categories.OrderBy(c => c.Archived)) // stable: the family's order within each group
        {
            var balance = CarryOver.Project(c.OpeningBalance,
                series.Select(m => new CategoryMonthInput(incomes.GetValueOrDefault(m.Month), m.Shares.GetValueOrDefault(c.Id), byCategory.GetValueOrDefault((c.Id, m.Month)))))[^1];
            var concepts = where.GetValueOrDefault(c.Id, []);
            if (BudgetMonths.Listed(month, c.CreatedIn, c.Archived, shares.GetValueOrDefault(c.Id), balance.Remaining, hadMovements: concepts.Count > 0))
            {
                listed.Add(new CategoryOverviewResponse(
                    c.Id, c.Name, c.Archived, shares.GetValueOrDefault(c.Id), balance.Target, balance.CarryIn, balance.Available, balance.Spent, balance.Remaining, concepts));
            }
        }

        return new MonthOverviewResponse(month, first, income, listed);
    }

    private static DateOnly FirstDay(int year, int month) => new(year, month, 1);

    /// <summary>The whole tree, archived items too, in the family's order: three small reads.</summary>
    private async Task<Tree> TreeAsync(CancellationToken cancellationToken)
    {
        var categories = await db.Categories.AsNoTracking().InFamilyOrder()
            .Select(c => new { c.Id, c.Name, Archived = c.ArchivedAt != null, c.OpeningBalance, c.CreatedAt })
            .ToListAsync(cancellationToken);
        var concepts = await db.Concepts.AsNoTracking().InFamilyOrder()
            .Select(c => new TreeItem(c.Id, c.Name, c.CategoryId))
            .ToListAsync(cancellationToken);
        var rubros = await db.Rubros.AsNoTracking().InFamilyOrder()
            .Select(r => new TreeItem(r.Id, r.Name, r.ConceptId))
            .ToListAsync(cancellationToken);
        var categoryOfConcept = concepts.ToDictionary(c => c.Id, c => c.ParentId);
        return new Tree(
            [.. categories.Select(c => new TreeCategory(c.Id, c.Name, c.Archived, c.OpeningBalance, Months.Of(DateOnly.FromDateTime(c.CreatedAt.UtcDateTime))))],
            concepts, rubros, rubros.ToDictionary(r => r.Id, r => categoryOfConcept[r.ParentId]));
    }

    /// <summary>
    /// Where each category was spent in the month (<paramref name="byRubro"/>: each rubro with movements, and its
    /// total): its concepts and those rubros, in the family's order, by category.
    /// </summary>
    private static Dictionary<Guid, IReadOnlyList<ConceptSpentResponse>> WhereSpent(Tree tree, Dictionary<Guid, decimal> byRubro) =>
        tree.Concepts
            .Select(c => (Concept: c, Rubros: tree.Rubros.Where(r => r.ParentId == c.Id && byRubro.ContainsKey(r.Id)).Select(r => new RubroSpentResponse(r.Id, r.Name, byRubro[r.Id])).ToList()))
            .Where(c => c.Rubros.Count > 0)
            .GroupBy(c => c.Concept.ParentId)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<ConceptSpentResponse>)[.. g.Select(c => new ConceptSpentResponse(c.Concept.Id, c.Concept.Name, c.Rubros.Sum(r => r.Spent), c.Rubros))]);

    private sealed record Tree(IReadOnlyList<TreeCategory> Categories, IReadOnlyList<TreeItem> Concepts, IReadOnlyList<TreeItem> Rubros, IReadOnlyDictionary<Guid, Guid> CategoryOf);

    private sealed record TreeCategory(Guid Id, string Name, bool Archived, decimal OpeningBalance, DateOnly CreatedIn);

    private sealed record TreeItem(Guid Id, string Name, Guid ParentId);
}
