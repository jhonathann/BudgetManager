using BudgetManager.Contracts.Budgeting;
using BudgetManager.Contracts.Import;
using BudgetManager.Domain.Budgeting;
using BudgetManager.Domain.Categories;

namespace BudgetManager.Import.Reading;

/// <summary>Which figure a check line compares.</summary>
public enum CheckFigure
{
    /// <summary>What a category spent in the month.</summary>
    Spent,

    /// <summary>What it has left at the end of the month (the sheet's carried difference).</summary>
    Remaining,
}

/// <summary>One comparison: what the app will calculate from what was read, against what the sheet says.</summary>
public sealed record CheckLine(string Category, DateOnly Month, CheckFigure Figure, decimal Read, decimal Sheet)
{
    /// <summary>The app rounds each target to the cent and the sheet doesn't, so up to a peso apart is the same.</summary>
    public bool Matches => Math.Abs(Read - Sheet) <= 1;
}

/// <summary>
/// The reading checked against the sheet's own summary (#27): each category's spending per month, and what it has
/// left at the end of each month as the app will calculate it (<see cref="CarryOver"/>, from the opening balance, the
/// month's income and its share) against the sheet's carried difference. If both match, the import is right. It
/// checks the reader's own request, whose fields are all there.
/// </summary>
public static class Check
{
    public static IReadOnlyList<CheckLine> Compare(ImportRequest request, SummaryTab summary, IReadOnlyList<DateOnly> months)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(summary);
        ArgumentNullException.ThrowIfNull(months);
        var lines = new List<CheckLine>();
        foreach (var category in request.Categories!)
        {
            var name = category.Name!;
            var inputs = months.Select(m => new CategoryMonthInput(
                request.Income!.Where(i => Months.Of(i.ReceivedOn!.Value) == m).Sum(i => i.Amount!.Value),
                request.Allocations!.Where(a => a.Month!.Value == m && TreeNames.Comparer.Equals(a.Category, name)).Sum(a => a.Share!.Value),
                request.Movements!.Where(v => TreeNames.Comparer.Equals(v.Category, name) && Months.Of(v.OccurredOn!.Value) == m).Sum(v => v.Amount!.Value))).ToList();
            var balances = CarryOver.Project(category.OpeningBalance!.Value, inputs);
            for (var i = 0; i < months.Count; i++)
            {
                lines.Add(new CheckLine(name, months[i], CheckFigure.Spent, inputs[i].Spent, summary.Spent.GetValueOrDefault((name, months[i]))));
                lines.Add(new CheckLine(name, months[i], CheckFigure.Remaining, balances[i].Remaining, summary.Difference.GetValueOrDefault((name, months[i]))));
            }
        }

        return lines;
    }
}
