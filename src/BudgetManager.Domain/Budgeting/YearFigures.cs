using BudgetManager.Domain.Categories;

namespace BudgetManager.Domain.Budgeting;

/// <summary>
/// What «Resumen»'s year view works out from a year's figures (D34, #153), each list holding the year's twelve months,
/// January first:
/// <list type="bullet">
/// <item>Savings is never spending (<see cref="IsSpending"/>): it is what was put away.</item>
/// <item>Averages and the highest month count only the closed months (<see cref="ClosedMonths"/>): the ones already
/// over, from the budget's start. The month in progress shows, but a half-finished month would pull them down.</item>
/// <item>Budget vs actual counts the closed months too, a category against what it had then (<see cref="MeasuredAgainst"/>:
/// a «Del mes» or fund one, what it carried in plus its targets, #164; a savings one, its targets). Whether it went over
/// follows what it had left, carried on, as Inicio's «Excedido» does: a month is over when it ended short by half a peso
/// or more (<see cref="MonthsShort"/>, <see cref="EndsShort"/>, <see cref="PlanStatus"/>); a savings month with a target
/// met it as Inicio's «Meta cumplida» (<see cref="MonthsMet"/>, <see cref="CategoryStatuses.GoalMet"/>).</item>
/// <item>The year's top rubros are those that spent the most, ties in the family's order (<see cref="Top"/>).</item>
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

    /// <summary>What the <paramref name="counted"/> months add up to (a plan, what was spent over them).</summary>
    public static decimal Sum(IReadOnlyList<decimal> months, IReadOnlyList<int> counted)
    {
        ArgumentNullException.ThrowIfNull(months);
        ArgumentNullException.ThrowIfNull(counted);
        return counted.Sum(i => months[i]);
    }

    /// <summary>How many of the <paramref name="counted"/> months ended short (what was left below 0 by half a peso or more).</summary>
    public static int MonthsShort(IReadOnlyList<decimal> remaining, IReadOnlyList<int> counted)
    {
        ArgumentNullException.ThrowIfNull(remaining);
        ArgumentNullException.ThrowIfNull(counted);
        return counted.Count(i => CategoryStatuses.IsShort(remaining[i]));
    }

    /// <summary>Whether the last of the <paramref name="counted"/> months ended short: over its plan with what it carried, as Inicio says.</summary>
    public static bool EndsShort(IReadOnlyList<decimal> remaining, IReadOnlyList<int> counted)
    {
        ArgumentNullException.ThrowIfNull(remaining);
        ArgumentNullException.ThrowIfNull(counted);
        return counted.Count > 0 && CategoryStatuses.IsShort(remaining[counted[^1]]);
    }

    /// <summary>
    /// What a «Del mes» or fund category had to spend over the <paramref name="counted"/> months (#164): what it brought
    /// into the first of them plus its targets since, so what was left at the last plus what it spent (the carry-over's
    /// «Disponible», D14, over the months). Spending more than this by half a peso is ending them short; 0 without counted
    /// months.
    /// </summary>
    public static decimal Available(IReadOnlyList<decimal> remaining, IReadOnlyList<decimal> spent, IReadOnlyList<int> counted)
    {
        ArgumentNullException.ThrowIfNull(remaining);
        ArgumentNullException.ThrowIfNull(spent);
        ArgumentNullException.ThrowIfNull(counted);
        return counted.Count == 0 ? 0 : remaining[counted[^1]] + Sum(spent, counted);
    }

    /// <summary>
    /// What a category is measured against over the <paramref name="counted"/> months: a «Del mes» or fund one, what it
    /// had (<see cref="Available"/>; nothing while no budget was ever saved, <paramref name="budgeted"/> false, since then
    /// nothing was carried); a savings one, its targets.
    /// </summary>
    public static decimal MeasuredAgainst(
        CategoryKind kind, IReadOnlyList<decimal> targets, IReadOnlyList<decimal> remaining, IReadOnlyList<decimal> spent, IReadOnlyList<int> counted, bool budgeted) =>
        !IsSpending(kind) ? Sum(targets, counted) : budgeted ? Available(remaining, spent, counted) : 0;

    /// <summary>
    /// How a category reads over the <paramref name="counted"/> months: a «Del mes» or fund one is over when it ended
    /// them short (<see cref="EndsShort"/>), else within what it had (a plan, or money carried in) or without either; a
    /// savings one has a target or not.
    /// </summary>
    public static YearPlanStatus PlanStatus(
        CategoryKind kind, IReadOnlyList<decimal> targets, IReadOnlyList<decimal> remaining, IReadOnlyList<decimal> spent, IReadOnlyList<int> counted, bool budgeted)
    {
        var plan = Sum(targets, counted);
        return !IsSpending(kind) ? (plan > 0 ? YearPlanStatus.Target : YearPlanStatus.NoTarget)
            : EndsShort(remaining, counted) ? YearPlanStatus.Over
            : plan > 0 || MeasuredAgainst(kind, targets, remaining, spent, counted, budgeted) > 0 ? YearPlanStatus.Within
            : YearPlanStatus.NoBudget;
    }

    /// <summary>How many of the <paramref name="counted"/> months had a target and met it (<see cref="CategoryStatuses.GoalMet"/>).</summary>
    public static int MonthsMet(IReadOnlyList<decimal> saved, IReadOnlyList<decimal> targets, IReadOnlyList<int> counted)
    {
        ArgumentNullException.ThrowIfNull(saved);
        ArgumentNullException.ThrowIfNull(targets);
        ArgumentNullException.ThrowIfNull(counted);
        return counted.Count(i => targets[i] > 0 && CategoryStatuses.GoalMet(targets[i], saved[i]));
    }

    /// <summary>How many of the <paramref name="counted"/> months had a target (what a savings category's months met are out of).</summary>
    public static int MonthsWithTarget(IReadOnlyList<decimal> targets, IReadOnlyList<int> counted)
    {
        ArgumentNullException.ThrowIfNull(targets);
        ArgumentNullException.ThrowIfNull(counted);
        return counted.Count(i => targets[i] > 0);
    }

    /// <summary>
    /// Where the <paramref name="count"/> largest of <paramref name="totals"/> above 0 are, the largest first, ties in
    /// their order (the year's top rubros, in the family's order).
    /// </summary>
    public static IReadOnlyList<int> Top(IReadOnlyList<decimal> totals, int count)
    {
        ArgumentNullException.ThrowIfNull(totals);
        return [.. Enumerable.Range(0, totals.Count).Where(i => totals[i] > 0).OrderByDescending(i => totals[i]).Take(count)];
    }

    /// <summary>
    /// <paramref name="part"/> as a share of <paramref name="whole"/> (0.25 for a quarter): what was saved of what came
    /// in, how far the highest month was above the average, what was spent of a plan. Null when there is no whole to share.
    /// </summary>
    public static decimal? Share(decimal part, decimal whole) => whole > 0 ? part / whole : null;
}
