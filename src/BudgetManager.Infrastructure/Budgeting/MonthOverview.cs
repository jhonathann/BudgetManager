using System.Data;
using BudgetManager.Contracts.Budgeting;
using BudgetManager.Domain.Budgeting;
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
        var incomes = await db.IncomeEntries.ReceivedByMonthAsync(first, month, cancellationToken);
        var income = incomes.GetValueOrDefault(month);
        if (series.Count == 0)
        {
            return new MonthOverviewResponse(month, BudgetMonths.Start(saved), income, []);
        }

        var spent = await db.Movements.SpentByRubroAndMonthAsync(first, month, cancellationToken);
        var tree = await BudgetTree.ReadAsync(db, cancellationToken);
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
            var used = series.Select(m => (m.Shares.GetValueOrDefault(c.Id), byCategory.ContainsKey((c.Id, m.Month)))).ToList();
            if (BudgetMonths.Listed(c.OpeningBalance, used, c.Archived, balance.Remaining))
            {
                var concepts = where.GetValueOrDefault(c.Id, []);
                listed.Add(new CategoryOverviewResponse(
                    c.Id, c.Name, c.Archived, shares.GetValueOrDefault(c.Id), balance.Target, balance.CarryIn, balance.Available, balance.Spent, balance.Remaining, concepts,
                    c.Color, c.Kind));
            }
        }

        return new MonthOverviewResponse(month, first, income, listed);
    }

    /// <summary>
    /// Where each category was spent in the month (<paramref name="byRubro"/>: each rubro with movements, and its
    /// total): its concepts and those rubros, in the family's order, by category.
    /// </summary>
    private static Dictionary<Guid, IReadOnlyList<ConceptSpentResponse>> WhereSpent(BudgetTree tree, Dictionary<Guid, decimal> byRubro) =>
        tree.Categories.ToDictionary(
            c => c.Id,
            c => (IReadOnlyList<ConceptSpentResponse>)[.. tree.ConceptsUnder(c.Id)
                .Select(k => (k.Concept, Rubros: k.Rubros.Where(r => byRubro.ContainsKey(r.Id)).Select(r => new RubroSpentResponse(r.Id, r.Name, byRubro[r.Id])).ToList()))
                .Where(k => k.Rubros.Count > 0)
                .Select(k => new ConceptSpentResponse(k.Concept.Id, k.Concept.Name, k.Rubros.Sum(r => r.Spent), k.Rubros))]);
}
