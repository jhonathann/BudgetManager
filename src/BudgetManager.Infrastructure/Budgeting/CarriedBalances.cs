using BudgetManager.Domain.Budgeting;

namespace BudgetManager.Infrastructure.Budgeting;

/// <summary>
/// Each category's money month by month from the budget's start (D14), through Domain's carry-over
/// (<see cref="CarryOver.Project"/>): each month's income, the share in force and what the category spent, net, by each
/// rubro's current place in the tree. The monthly view (<see cref="MonthOverview"/>) and «Resumen»'s year
/// (<see cref="YearSummary"/>) both work it out here, so the year's «Excedido» is Inicio's (D34).
/// </summary>
internal sealed class CarriedBalances(
    IReadOnlyList<(DateOnly Month, IReadOnlyDictionary<Guid, decimal> Shares)> series,
    IReadOnlyDictionary<DateOnly, decimal> income,
    BudgetTree tree,
    IEnumerable<(Guid RubroId, DateOnly Month, decimal Total)> spent)
{
    private readonly Dictionary<(Guid Category, DateOnly Month), decimal> _spent = spent
        .GroupBy(s => (tree.CategoryOf[s.RubroId], s.Month))
        .ToDictionary(g => g.Key, g => g.Sum(s => s.Total));

    /// <summary>Whether the category had movements in the month.</summary>
    public bool HadMovements(Guid categoryId, DateOnly month) => _spent.ContainsKey((categoryId, month));

    /// <summary>The category's months of the budget, its first first.</summary>
    public IReadOnlyList<CategoryMonthBalance> Of(BudgetTree.TreeCategory category) =>
        CarryOver.Project(category.OpeningBalance,
            series.Select(m => new CategoryMonthInput(income.GetValueOrDefault(m.Month), m.Shares.GetValueOrDefault(category.Id), _spent.GetValueOrDefault((category.Id, m.Month)))));
}
