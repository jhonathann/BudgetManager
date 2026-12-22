using BudgetManager.Contracts.Budgeting;
using BudgetManager.Domain.Budgeting;

namespace BudgetManager.Ui.Budgeting;

/// <summary>
/// What Inicio shows for a category (#91): its status (Domain's rule, <see cref="CategoryStatuses"/>) and how it is
/// named, the figure beside it, and how much of what was available is spent.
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
        CategoryStatus.GoalMet => "Meta cumplida",
        _ => throw Unknown(status),
    };

    /// <summary>The class that colours a status's tag and bar (budget.css's screen pieces).</summary>
    public static string StatusClass(CategoryStatus status) => status switch
    {
        CategoryStatus.Idle => "status-idle",
        CategoryStatus.OnTrack => "status-on-track",
        CategoryStatus.NearLimit => "status-near",
        CategoryStatus.Over => "status-over",
        CategoryStatus.GoalMet => "status-goal",
        _ => throw Unknown(status),
    };

    /// <summary>
    /// The figure beside a category: for a savings category what it put away this month ("Ahorrado", whatever its
    /// balance); for an ordinary one what it overspent, as a positive amount ("Excedido por"), or else what is left
    /// ("Te quedan").
    /// </summary>
    public static (string Label, decimal Amount) Headline(CategoryOverviewResponse c) =>
        c.IsSavings ? ("Ahorrado", c.Spent)
        : Status(c) == CategoryStatus.Over ? ("Excedido por", -c.Remaining)
        : ("Te quedan", c.Remaining);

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

    /// <summary>How full a bar is, 0 to 100: full once all was spent or more than was available, empty when nothing was.</summary>
    public static double Bar(decimal spent, decimal available) =>
        spent > available ? 100 : available > 0 && spent > 0 ? (double)(spent / available * 100) : 0;

    private static ArgumentOutOfRangeException Unknown(CategoryStatus status) =>
        new(nameof(status), status, "A status Inicio doesn't know how to show.");
}

/// <summary>
/// The month's totals over the categories listed (#91), each named after the field it sums: what was available
/// (targets plus what each brought), spent and is left, what they brought from the month before, the share of income
/// given to categories, and the names of the overspent ones (savings categories never are).
/// </summary>
public sealed record MonthTotals(decimal Available, decimal Spent, decimal Remaining, decimal CarryIn, decimal Share, IReadOnlyList<string> Overspent)
{
    public static MonthTotals Of(IReadOnlyList<CategoryOverviewResponse> categories) =>
        new(
            categories.Sum(c => c.Available), categories.Sum(c => c.Spent), categories.Sum(c => c.Remaining), categories.Sum(c => c.CarryIn),
            categories.Sum(c => c.Share), [.. categories.Where(c => OverviewFigures.Status(c) == CategoryStatus.Over).Select(c => c.Name)]);
}
