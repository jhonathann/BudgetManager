using BudgetManager.Contracts.Budgeting;
using BudgetManager.Domain.Budgeting;

namespace BudgetManager.Ui.Budgeting;

/// <summary>
/// What Inicio shows for a category (#91): its status (Domain's rule, <see cref="CategoryStatuses"/>) and how it is
/// named, what is left or overspent or put away, and how much of what was available is spent.
/// </summary>
public static class OverviewFigures
{
    public static CategoryStatus Status(CategoryOverviewResponse c) => CategoryStatuses.Of(c.Target, c.Available, c.Spent, c.IsSavings);

    public static string StatusText(CategoryStatus status) => status switch
    {
        CategoryStatus.Idle => "Sin gastos",
        CategoryStatus.OnTrack => "En curso",
        CategoryStatus.NearLimit => "Casi al límite",
        CategoryStatus.Over => "Excedido",
        _ => "Meta cumplida",
    };

    /// <summary>The class that colours a status's tag and bar (budget.css).</summary>
    public static string StatusClass(CategoryStatus status) => status switch
    {
        CategoryStatus.Idle => "status-idle",
        CategoryStatus.OnTrack => "status-on-track",
        CategoryStatus.NearLimit => "status-near",
        CategoryStatus.Over => "status-over",
        _ => "status-goal",
    };

    /// <summary>
    /// The figure beside a category: what it overspent, as a positive amount ("Excedido por"), what a savings category
    /// put away once its goal is met ("Ahorrado"), or else what is left ("Te quedan").
    /// </summary>
    public static (string Label, decimal Amount) Left(CategoryOverviewResponse c) => Status(c) switch
    {
        CategoryStatus.Over => ("Excedido por", -c.Remaining),
        CategoryStatus.GoalMet => ("Ahorrado", c.Spent),
        _ => ("Te quedan", c.Remaining),
    };

    /// <summary>
    /// The share of what was available that was spent, in whole percent rounded toward what is left: below 100 % down,
    /// above it up, so "100 %" never shows with money left or overspent. None when nothing was available, or refunds
    /// outweigh what was spent.
    /// </summary>
    public static decimal? Used(decimal spent, decimal available)
    {
        if (available <= 0 || spent < 0)
        {
            return null;
        }

        var percent = spent / available * 100;
        return (percent < 100 ? Math.Floor(percent) : Math.Ceiling(percent)) / 100;
    }

    /// <summary>How full a category's bar is, 0 to 100: full once all was spent or it is overspent.</summary>
    public static double Bar(CategoryOverviewResponse c) =>
        c.Remaining < 0 ? 100 : c.Available > 0 && c.Spent > 0 ? (double)Math.Min(c.Spent / c.Available * 100, 100) : 0;
}

/// <summary>
/// The month's totals over the categories listed (#91): what was available (targets plus what each brought), spent
/// and left, what they brought from the month before, the share of income given to categories, and the overspent ones
/// (savings categories never are).
/// </summary>
public sealed record MonthTotals(decimal Available, decimal Spent, decimal Left, decimal CarryIn, decimal Assigned, IReadOnlyList<string> Over)
{
    public static MonthTotals Of(IReadOnlyList<CategoryOverviewResponse> categories)
    {
        var available = categories.Sum(c => c.Available);
        var spent = categories.Sum(c => c.Spent);
        return new MonthTotals(
            available, spent, available - spent, categories.Sum(c => c.CarryIn), categories.Sum(c => c.Share),
            [.. categories.Where(c => OverviewFigures.Status(c) == CategoryStatus.Over).Select(c => c.Name)]);
    }
}
