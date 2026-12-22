using BudgetManager.Contracts.Budgeting;
using BudgetManager.Domain.Budgeting;
using BudgetManager.Domain.Categories;

namespace BudgetManager.Ui.Budgeting;

/// <summary>
/// What Inicio shows for a category (#91): its status (Domain's rule, <see cref="CategoryStatuses"/>) and how it is
/// named, the figure beside it, and how much of what was available is spent.
/// </summary>
public static class OverviewFigures
{
    /// <summary>What a savings category put away, wherever Inicio names it.</summary>
    private const string Saved = "Ahorrado";

    public static CategoryStatus Status(CategoryOverviewResponse c) => CategoryStatuses.Of(c.Target, c.Available, c.Spent, c.Kind);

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
        CategoryStatus.NearLimit => "status-near-limit",
        CategoryStatus.Over => "status-over",
        CategoryStatus.GoalMet => "status-goal-met",
        _ => throw Unknown(status),
    };

    /// <summary>
    /// The figure beside a category: for a savings category what it put away this month ("Ahorrado", whatever its
    /// balance); for one overspent what it overspent, as a positive amount ("Excedido por"); else for a fund what it
    /// has now ("En el fondo"), and for a «Del mes» one what is left ("Te quedan").
    /// </summary>
    public static (string Label, decimal Amount) Headline(CategoryOverviewResponse c) =>
        c.Kind == CategoryKind.Savings ? (Saved, c.Spent)
        : Status(c) == CategoryStatus.Over ? ("Excedido por", -c.Remaining)
        : c.Kind == CategoryKind.Fund ? ("En el fondo", c.Remaining)
        : ("Te quedan", c.Remaining);

    /// <summary>
    /// What a card's bar and percentage measure, and how its line names it: for a savings category what it put away of
    /// its target ("Ahorrado"), for any other (del mes or a fund) what it spent of what was available ("Gastado").
    /// </summary>
    public static (string Label, decimal Amount, decimal Of) Measured(CategoryOverviewResponse c) =>
        c.Kind == CategoryKind.Savings ? (Saved, c.Spent, c.Target) : ("Gastado", c.Spent, c.Available);

    /// <summary>
    /// The panel's three figures for a category: its target, then for a savings category what it put away and what is
    /// still missing for its target («Te falta», 0 once met), for any other (del mes or a fund) what it spent and its
    /// headline.
    /// </summary>
    public static IReadOnlyList<(string Label, decimal Amount)> PanelFigures(CategoryOverviewResponse c)
    {
        var (label, amount, _) = Measured(c);
        return [("Meta", c.Target), (label, amount), c.Kind == CategoryKind.Savings ? ("Te falta", Math.Max(c.Target - c.Spent, 0)) : Headline(c)];
    }

    /// <summary>
    /// The share of what a card measures against that was spent (or put away), in whole percent rounded toward what is
    /// left: below 100 % down, above it up, so "100 %" shows exactly when what is left (or missing) shows as «$ 0»
    /// (<see cref="CategoryStatuses.ShowsAsNone"/>). A savings card goes past 100 % once it puts away half a peso or
    /// more beyond its target. None when there was nothing to measure against, or refunds outweigh what was spent.
    /// </summary>
    public static decimal? Used(decimal spent, decimal of)
    {
        if (of <= 0 || spent < 0)
        {
            return null;
        }

        if (spent > 0 && CategoryStatuses.ShowsAsNone(of - spent))
        {
            return 1m;
        }

        var percent = spent / of * 100;
        return (percent < 100 ? Math.Floor(percent) : Math.Ceiling(percent)) / 100;
    }

    /// <summary>
    /// How full a bar is, 0 to 100: full once overspent (half a peso or more past what it measures against, also when that
    /// is below 0 and nothing was spent) or when what is left shows as «$ 0»; empty when nothing was spent.
    /// </summary>
    public static double Bar(decimal spent, decimal of) =>
        CategoryStatuses.Overspent(of, spent) ? 100
        : of > 0 && spent > 0 ? (CategoryStatuses.ShowsAsNone(of - spent) ? 100 : (double)Math.Min(spent / of * 100, 100))
        : 0;

    private static ArgumentOutOfRangeException Unknown(CategoryStatus status) =>
        new(nameof(status), status, "A status Inicio doesn't know how to show.");
}

/// <summary>
/// The month's totals over the categories listed (#91), each named after the field it sums: what was available
/// (targets plus what each brought) and what they brought from the month before, the share of income given to
/// categories, the same sums for each kind (<see cref="Spending"/>, <see cref="Funds"/>, <see cref="Savings"/>), and the
/// names of the overspent ones (savings categories never are).
/// </summary>
public sealed record MonthTotals(
    decimal Available, decimal CarryIn, decimal Share, KindTotals Spending, KindTotals Funds, KindTotals Savings, IReadOnlyList<string> Overspent)
{
    public static MonthTotals Of(IReadOnlyList<CategoryOverviewResponse> categories) =>
        new(
            categories.Sum(c => c.Available), categories.Sum(c => c.CarryIn), categories.Sum(c => c.Share),
            KindTotals.Of(categories, CategoryKind.Spending), KindTotals.Of(categories, CategoryKind.Fund), KindTotals.Of(categories, CategoryKind.Savings),
            [.. categories.Where(c => OverviewFigures.Status(c) == CategoryStatus.Over).Select(c => c.Name)]);
}

/// <summary>The categories of one kind, summed: how many, their targets, what was available, spent and is left.</summary>
public sealed record KindTotals(int Count, decimal Target, decimal Available, decimal Spent, decimal Remaining)
{
    public static KindTotals Of(IReadOnlyList<CategoryOverviewResponse> categories, CategoryKind kind)
    {
        var ofKind = categories.Where(c => c.Kind == kind).ToList();
        return new(ofKind.Count, ofKind.Sum(c => c.Target), ofKind.Sum(c => c.Available), ofKind.Sum(c => c.Spent), ofKind.Sum(c => c.Remaining));
    }
}
