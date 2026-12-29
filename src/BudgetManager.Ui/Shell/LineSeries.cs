namespace BudgetManager.Ui.Shell;

/// <summary>
/// A line on a <c>LineChart</c>: a value for each of its months, its look (a class in budget.css, also on its points),
/// and whether the area under it is filled.
/// </summary>
public sealed record LineSeries(string Class, IReadOnlyList<decimal> Values, bool Area = false);
