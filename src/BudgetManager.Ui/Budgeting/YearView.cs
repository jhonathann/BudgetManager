using BudgetManager.Contracts.Budgeting;
using BudgetManager.Domain.Budgeting;
using BudgetManager.Ui.Shell;

namespace BudgetManager.Ui.Budgeting;

/// <summary>
/// «Resumen»'s year in figures (D34, #153), from the API's month-by-month answer (<see cref="Summary"/>) through Domain's
/// rules (<see cref="YearFigures"/>), for the device's <c>today</c>: the closed months the averages count, the month in
/// progress (when the year is this one), what was spent each month and in the year (savings left out), what was saved,
/// what came in, the average and highest month of spending, when the budget starts if no month closed before it
/// (<see cref="StartsLater"/>), each category's rows (<see cref="YearCategory"/>), the charts' bars
/// (<see cref="Bars"/>, <see cref="Flows"/>), budget vs actual (<see cref="Plans"/>, <see cref="SavingsTargetShare"/>)
/// and the top rubros (<see cref="TopRubros"/>). Lists are worked out once, here; cheap figures from them are properties.
/// The screen only formats them.
/// </summary>
public sealed record YearView(
    YearSummaryResponse Summary, IReadOnlyList<int> Closed, int? InProgress, IReadOnlyList<decimal> MonthSpent, decimal Spent,
    decimal Saved, decimal Income, bool HasSavings, decimal? Average, int? Highest, DateOnly? StartsLater, bool HasShares,
    IReadOnlyList<YearCategory> Categories, IReadOnlyList<YearBar> Bars, IReadOnlyList<YearFlow> Flows,
    IReadOnlyList<YearPlan> Plans, IReadOnlyList<YearTopRubro> TopRubros)
{
    /// <summary>How a row with no share of spending reads (savings, or one that spent nothing net).</summary>
    public const string NoShare = "—";

    /// <summary>How many rubros «Los rubros que más se llevaron» lists (D34).</summary>
    public const int TopCount = 8;

    /// <summary>A month of the year (0 for January), by its first day.</summary>
    public DateOnly Month(int index) => new(Summary.Year, index + 1, 1);

    /// <summary>How far the highest month was above the average (0.25 for a quarter); null when it wasn't above it.</summary>
    public decimal? AboveAverage =>
        Highest is { } highest && Average is { } average && YearFigures.Share(MonthSpent[highest] - average, average) is { } over && over > 0 ? over : null;

    /// <summary>
    /// What the savings categories with a target put away of it over the closed months, rounded as Inicio's cards
    /// (<see cref="OverviewFigures.Used"/>: 100 % exactly when met); null when none had one.
    /// </summary>
    public decimal? SavingsTargetShare
    {
        get
        {
            var targeted = Plans.Where(p => p.Status == YearPlanStatus.Target).ToList();
            return targeted.Count == 0 ? null : SavedOfTarget(targeted.Sum(p => p.Spent), targeted.Sum(p => p.Plan));
        }
    }

    /// <summary>Whether «Presupuesto frente a lo gastado» shows: once a month has closed, with a category to compare.</summary>
    public bool ShowsPlans => Closed.Count > 0 && Plans.Count > 0;

    /// <summary>Whether «Los rubros que más se llevaron» shows: when a rubro spent anything.</summary>
    public bool ShowsTopRubros => TopRubros.Count > 0;

    /// <summary>What was saved of what came in; null without income.</summary>
    public decimal? SavedShare => YearFigures.Share(Saved, Income);

    /// <summary>The busiest month's bar in «Gasto por mes» (what its categories that spent add up to): its height; 0 when none spent.</summary>
    public decimal SpendingTop => Bars.Max(b => b.Stacked);

    /// <summary>The largest month's income, spending or saving: the height of «Ingresos, gasto y ahorro»; 0 when there is none.</summary>
    public decimal FlowTop => Flows.Max(f => Math.Max(f.Income, Math.Max(f.Spent, f.Saved)));

    /// <summary>The spending categories that are part of any month's bar, in the table's order (the chart's legend).</summary>
    public IReadOnlyList<CategoryYearResponse> SpendingCategories =>
        [.. Categories.Select(c => c.Category).Where(c => Bars.Any(b => b.Segments.Any(s => s.Category == c)))];

    /// <summary>Where the average line sits, as a share of the chart's height; null without an average above 0 or a chart.</summary>
    public decimal? AverageHeight => Average is { } average && average > 0 && SpendingTop > 0 ? average / SpendingTop : null;

    public static YearView Of(YearSummaryResponse summary, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(summary);
        var closed = YearFigures.ClosedMonths(summary.Year, summary.BudgetStartsOn, today);
        var spending = summary.Categories.Where(c => YearFigures.IsSpending(c.Kind)).ToList();
        var savings = summary.Categories.Where(c => !YearFigures.IsSpending(c.Kind)).ToList();
        decimal[] monthSpent = [.. Enumerable.Range(0, 12).Select(i => spending.Sum(c => c.Spent[i]))];
        decimal[] monthSaved = [.. Enumerable.Range(0, 12).Select(i => savings.Sum(c => c.Spent[i]))];

        // Each level's shares of the year's spending add up to 100 % (WholePercents), over what each row spent net.
        var categoryShares = Shares([.. summary.Categories.Select(c => (c.CategoryId, c.Kind, c.Spent.Sum()))]);
        var conceptShares = Shares([.. summary.Categories.SelectMany(c => c.Concepts.Select(k => (k.ConceptId, c.Kind, k.Spent.Sum())))]);
        var rubroShares = Shares([.. summary.Categories.SelectMany(c => c.Concepts.SelectMany(k => k.Rubros.Select(r => (r.RubroId, c.Kind, r.Spent.Sum()))))]);

        var categories = summary.Categories.Select(c => new YearCategory(
            c,
            Row(c.CategoryId, c.Name, c.Archived, YearRowLevel.Category, c.Spent, categoryShares[c.CategoryId]),
            [.. c.Concepts.SelectMany(k => (IEnumerable<YearRow>)[
                Row(k.ConceptId, k.Name, k.Archived, YearRowLevel.Concept, k.Spent, conceptShares[k.ConceptId]),
                .. k.Rubros.Select(r => Row(r.RubroId, r.Name, r.Archived, YearRowLevel.Rubro, r.Spent, rubroShares[r.RubroId])),
            ])])).ToList();

        return new YearView(
            Summary: summary,
            Closed: closed,
            InProgress: today.Year == summary.Year ? today.Month - 1 : null,
            MonthSpent: monthSpent,
            Spent: monthSpent.Sum(),
            Saved: monthSaved.Sum(),
            Income: summary.Income.Sum(),
            HasSavings: savings.Count > 0,
            Average: YearFigures.Average(monthSpent, closed),
            Highest: YearFigures.Highest(monthSpent, closed),
            StartsLater: closed.Count == 0 && summary.BudgetStartsOn is { } start && start > new DateOnly(summary.Year, 1, 1) ? start : null,
            HasShares: categoryShares.Values.Any(s => s != NoShare),
            Categories: categories,
            Bars: StackBars(summary.Categories, monthSpent),
            Flows: FlowBars(summary.Income, monthSpent, monthSaved),
            Plans: PlansOf(summary.Categories, closed),
            TopRubros: TopOf(categories));

        YearRow Row(Guid key, string name, bool archived, YearRowLevel level, IReadOnlyList<decimal> months, string share) =>
            new(key, name, archived, level, months, months.Sum(), YearFigures.Average(months, closed), months.Max(), share);
    }

    // Each row's whole percentage of its level's spending, by its id; «—» for one that counts none (YearFigures.CountedSpending).
    private static Dictionary<Guid, string> Shares(IReadOnlyList<(Guid Id, Domain.Categories.CategoryKind Kind, decimal Total)> rows)
    {
        var counted = rows.Select(r => YearFigures.CountedSpending(r.Kind, r.Total)).ToList();
        var percents = WholePercents.Of(counted);
        var whole = counted.Sum();
        return rows.Select((r, i) => (r.Id, Share: counted[i] > 0 ? WholePercents.Text(percents[i], counted[i], whole) : NoShare))
            .ToDictionary(r => r.Id, r => r.Share);
    }

    /// <summary>
    /// «Presupuesto frente a lo gastado»: over the closed months, each category's plan (its targets) and what it spent,
    /// in the table's order, and how it reads (<see cref="YearFigures.PlanStatus"/>). A «Del mes» or fund category is
    /// measured against what it had, carried in included (<see cref="YearFigures.Available"/>, #164): over when it ended
    /// the months short, as Inicio's «Excedido», so its bar passes the mark exactly then; it counts the months that ended
    /// short. A savings one is measured against its target: its months with one and those that met it (Inicio's «Meta
    /// cumplida»). Listed when it had a plan or spending then, or ended short. What was used is rounded as Inicio's cards.
    /// </summary>
    private static YearPlan[] PlansOf(IReadOnlyList<CategoryYearResponse> categories, IReadOnlyList<int> closed) =>
        [.. categories
            .Select(c => (Category: c, Plan: YearFigures.Sum(c.Targets, closed), Spent: YearFigures.Sum(c.Spent, closed),
                Available: YearFigures.IsSpending(c.Kind) ? YearFigures.Available(c.Remaining, c.Spent, closed) : YearFigures.Sum(c.Targets, closed)))
            .Select(c => (c.Category, c.Plan, c.Spent, c.Available, Status: YearFigures.PlanStatus(c.Category.Kind, c.Plan, c.Available, c.Category.Remaining, closed)))
            .Where(c => c.Plan > 0 || c.Spent != 0 || c.Status == YearPlanStatus.Over)
            .Select(c => YearFigures.IsSpending(c.Category.Kind)
                ? new YearPlan(c.Category, c.Plan, c.Available, c.Spent, c.Status, YearFigures.MonthsShort(c.Category.Remaining, closed), closed.Count, OverviewFigures.Used(c.Spent, c.Available))
                : new YearPlan(
                    c.Category, c.Plan, c.Available, c.Spent, c.Status,
                    YearFigures.MonthsMet(c.Category.Spent, c.Category.Targets, closed), YearFigures.MonthsWithTarget(c.Category.Targets, closed),
                    SavedOfTarget(c.Spent, c.Plan)))];

    // What savings put away of their target, rounded as Inicio's; taking out more than was put away is none of it.
    private static decimal? SavedOfTarget(decimal saved, decimal target) => OverviewFigures.Used(Math.Max(saved, 0), target);

    /// <summary>
    /// «Los rubros que más se llevaron»: the spending rubros that spent the most in the year (YearFigures.Top), ties in
    /// the table's order, each with its concept's row.
    /// </summary>
    private static YearTopRubro[] TopOf(IReadOnlyList<YearCategory> categories)
    {
        var rubros = categories.Where(c => YearFigures.IsSpending(c.Category.Kind))
            .SelectMany(c =>
            {
                var rows = c.Details.ToDictionary(d => d.Key);
                return c.Category.Concepts.SelectMany(k => k.Rubros.Select(r => new YearTopRubro(c.Category, rows[k.ConceptId], rows[r.RubroId])));
            })
            .ToList();
        return [.. YearFigures.Top([.. rubros.Select(r => r.Row.Total)], TopCount).Select(i => rubros[i])];
    }

    /// <summary>
    /// «Gasto por mes»: each month's bar, its spending categories that spent stacked in the table's order
    /// (<see cref="YearFigures.CountedSpending"/>: one that got money back that month has no part, though the month's
    /// total, <paramref name="monthSpent"/>, still nets it), as tall as they add up to against the busiest month's.
    /// </summary>
    private static YearBar[] StackBars(IReadOnlyList<CategoryYearResponse> categories, decimal[] monthSpent)
    {
        var months = Enumerable.Range(0, 12)
            .Select(i => categories.Select(c => (Category: c, Counted: YearFigures.CountedSpending(c.Kind, c.Spent[i]))).Where(c => c.Counted > 0).ToList())
            .ToList();
        var top = months.Max(m => m.Sum(c => c.Counted));
        return [.. months.Select((spent, i) =>
        {
            var stacked = spent.Sum(c => c.Counted);
            var percents = WholePercents.Of([.. spent.Select(c => c.Counted)]); // a bar's shares add up to 100 %, as the table's
            return new YearBar(i, monthSpent[i], stacked, Height(stacked, top),
                [.. spent.Select((c, at) => new YearSegment(c.Category, c.Counted, WholePercents.Text(percents[at], c.Counted, stacked)))]);
        })];
    }

    /// <summary>«Ingresos, gasto y ahorro»: each month's income, spending and saving against the year's largest, and the share saved.</summary>
    private static YearFlow[] FlowBars(IReadOnlyList<decimal> income, decimal[] spent, decimal[] saved)
    {
        var top = Enumerable.Range(0, 12).Max(i => Math.Max(income[i], Math.Max(spent[i], saved[i])));
        return [.. Enumerable.Range(0, 12).Select(i => new YearFlow(
            i, income[i], spent[i], saved[i], Height(income[i], top), Height(spent[i], top), Height(saved[i], top), YearFigures.Share(saved[i], income[i])))];
    }

    // A bar's height as a share of its chart's (0 to 1: the chart's top is its largest bar): none for nothing or less.
    private static decimal Height(decimal amount, decimal top) => amount > 0 ? amount / top : 0;
}

/// <summary>A category's rows: its own, then (opened) each concept's followed by its rubros'.</summary>
public sealed record YearCategory(CategoryYearResponse Category, YearRow Row, IReadOnlyList<YearRow> Details);

/// <summary>What a row of the table is.</summary>
public enum YearRowLevel
{
    Category,
    Concept,
    Rubro,
}

/// <summary>
/// One row of the table: what it is, its twelve months, its total, average over the closed months, busiest month's
/// amount, and share of the year's spending as it reads.
/// </summary>
public sealed record YearRow(Guid Key, string Name, bool Archived, YearRowLevel Level, IReadOnlyList<decimal> Months, decimal Total, decimal? Average, decimal Busiest, string Share);

/// <summary>
/// A month's bar in «Gasto por mes»: the month's spending (net, its label), what its categories that spent add up to
/// (<see cref="Stacked"/>, what the bar shows), its height (0 to 1 of the chart), and a segment per category that spent.
/// </summary>
public sealed record YearBar(int Month, decimal Total, decimal Stacked, decimal Height, IReadOnlyList<YearSegment> Segments);

/// <summary>A category's part of a month's bar: what it spent, and its share of the bar as it reads (a month's add up to 100 %, WholePercents).</summary>
public sealed record YearSegment(CategoryYearResponse Category, decimal Amount, string ShareOfBar);

/// <summary>A month in «Ingresos, gasto y ahorro»: what came in, was spent and saved, their heights (0 to 1), and the share saved.</summary>
public sealed record YearFlow(int Month, decimal Income, decimal Spent, decimal Saved, decimal IncomeHeight, decimal SpentHeight, decimal SavedHeight, decimal? SavedShare);

/// <summary>
/// A category in «Presupuesto frente a lo gastado», over the closed months: its plan (its targets), what it had
/// (<see cref="Available"/>: the plan plus what it carried in for a «Del mes» or fund category, #164; a savings one's is
/// its plan) and what it spent, how it reads (<see cref="YearPlanStatus"/>), its months that ended short (spending) or
/// met their target (savings) out of <see cref="OutOf"/> (the closed months, or a savings category's months with a
/// target), and what it used of what it had as a share rounded as Inicio's (null when it had nothing, or refunds
/// outweigh what was spent).
/// </summary>
public sealed record YearPlan(CategoryYearResponse Category, decimal Plan, decimal Available, decimal Spent, YearPlanStatus Status, int Months, int OutOf, decimal? Used);

/// <summary>One of «Los rubros que más se llevaron»: its category, its concept's row and its own (its total and share of spending).</summary>
public sealed record YearTopRubro(CategoryYearResponse Category, YearRow Concept, YearRow Row);
