using BudgetManager.Contracts.Budgeting;
using BudgetManager.Domain.Budgeting;

namespace BudgetManager.Ui.Budgeting;

/// <summary>
/// «Resumen»'s year in figures (D34, #153), from the API's month-by-month answer through Domain's rules
/// (<see cref="YearFigures"/>), for the device's <c>today</c>: the closed months the averages count, the month in
/// progress (when the year is this one), what was spent each month and in the year (savings left out), what was saved,
/// what came in, and the average and highest month of spending.
/// </summary>
internal sealed record YearView(
    YearSummaryResponse Year, IReadOnlyList<int> Closed, int? InProgress, IReadOnlyList<decimal> MonthSpent, decimal Spent,
    decimal Saved, decimal Income, bool HasSavings, decimal? Average, int? Highest)
{
    /// <summary>A month of the year (0 for January), by its first day.</summary>
    public DateOnly Month(int index) => new(Year.Year, index + 1, 1);

    public static YearView Of(YearSummaryResponse year, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(year);
        var closed = YearFigures.ClosedMonths(year.Year, year.BudgetStartsOn, today);
        var spending = year.Categories.Where(c => YearFigures.IsSpending(c.Kind)).ToList();
        var savings = year.Categories.Where(c => !YearFigures.IsSpending(c.Kind)).ToList();
        decimal[] monthSpent = [.. Enumerable.Range(0, 12).Select(i => spending.Sum(c => c.Spent[i]))];
        return new YearView(
            year, closed, today.Year == year.Year ? today.Month - 1 : null, monthSpent, monthSpent.Sum(),
            savings.Sum(c => c.Spent.Sum()), year.Income.Sum(), savings.Count > 0,
            YearFigures.Average(monthSpent, closed), YearFigures.Highest(monthSpent, closed));
    }
}
