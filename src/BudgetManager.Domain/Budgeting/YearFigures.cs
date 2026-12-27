using BudgetManager.Domain.Categories;

namespace BudgetManager.Domain.Budgeting;

/// <summary>
/// What «Resumen»'s year view works out from a year's figures (D34, #153), each list holding the year's twelve months,
/// January first:
/// <list type="bullet">
/// <item>Savings is never spending (<see cref="IsSpending"/>): it is what was put away.</item>
/// <item>Averages and the highest month count only the closed months (<see cref="ClosedMonths"/>): the ones already
/// over, from the budget's start. The month in progress shows, but a half-finished month would pull them down.</item>
/// <item>Shares of spending are of the whole year, the month in progress included, and count what each row spent net
/// (<see cref="CountedSpending"/>): savings and a row that got back more than it spent count none, and have no share.</item>
/// </list>
/// </summary>
public static class YearFigures
{
    /// <summary>Whether a category's money is spending: «Del mes» and funds are; savings is put away.</summary>
    public static bool IsSpending(CategoryKind kind) => kind != CategoryKind.Savings;

    /// <summary>
    /// What a row (a category, concept or rubro, of a category of <paramref name="kind"/>) counts toward the year's
    /// shares of spending: what it spent net, when that is spending and above 0; else nothing (it has no share).
    /// </summary>
    public static decimal CountedSpending(CategoryKind kind, decimal total) => IsSpending(kind) ? Math.Max(total, 0) : 0;

    /// <summary>
    /// The months of <paramref name="year"/> (0 for January) that averages count: from the budget's start (January when
    /// there is none), up to the month of <paramref name="today"/>, not including it.
    /// </summary>
    public static IReadOnlyList<int> ClosedMonths(int year, DateOnly? budgetStartsOn, DateOnly today)
    {
        var from = budgetStartsOn ?? new DateOnly(year, 1, 1);
        var current = new DateOnly(today.Year, today.Month, 1);
        return [.. Enumerable.Range(0, 12).Where(i => new DateOnly(year, i + 1, 1) is var month && month >= from && month < current)];
    }

    /// <summary>The average of <paramref name="months"/> over the <paramref name="counted"/> ones; null when none is.</summary>
    public static decimal? Average(IReadOnlyList<decimal> months, IReadOnlyList<int> counted)
    {
        ArgumentNullException.ThrowIfNull(months);
        ArgumentNullException.ThrowIfNull(counted);
        return counted.Count == 0 ? null : counted.Sum(i => months[i]) / counted.Count;
    }

    /// <summary>
    /// The <paramref name="counted"/> month with the most (the first of a tie); null when none is counted, or none of
    /// them spent anything.
    /// </summary>
    public static int? Highest(IReadOnlyList<decimal> months, IReadOnlyList<int> counted)
    {
        ArgumentNullException.ThrowIfNull(months);
        ArgumentNullException.ThrowIfNull(counted);
        return counted.Count > 0 && counted.MaxBy(i => months[i]) is var highest && months[highest] > 0 ? highest : null;
    }

    /// <summary>
    /// <paramref name="part"/> as a share of <paramref name="whole"/> (0.25 for a quarter): what was saved of what came
    /// in, how far the highest month was above the average. Null when there is no whole to share.
    /// </summary>
    public static decimal? Share(decimal part, decimal whole) => whole > 0 ? part / whole : null;
}
