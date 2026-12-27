using BudgetManager.Contracts.Budgeting;
using BudgetManager.Domain.Budgeting;
using BudgetManager.Ui.Shell;

namespace BudgetManager.Ui.Budgeting;

/// <summary>
/// «Resumen»'s year in figures (D34, #153), from the API's month-by-month answer (<see cref="Summary"/>) through Domain's
/// rules (<see cref="YearFigures"/>), for the device's <c>today</c>: the closed months the averages count, the month in
/// progress (when the year is this one), what was spent each month and in the year (savings left out), what was saved,
/// what came in, the average and highest month of spending, when the budget starts if no month closed before it
/// (<see cref="StartsLater"/>), and each category's rows (<see cref="YearCategory"/>). The screen only formats them.
/// </summary>
public sealed record YearView(
    YearSummaryResponse Summary, IReadOnlyList<int> Closed, int? InProgress, IReadOnlyList<decimal> MonthSpent, decimal Spent,
    decimal Saved, decimal Income, bool HasSavings, decimal? Average, int? Highest, DateOnly? StartsLater, bool HasShares,
    IReadOnlyList<YearCategory> Categories, IReadOnlyList<decimal> MonthSaved)
{
    /// <summary>A month of the year (0 for January), by its first day.</summary>
    public DateOnly Month(int index) => new(Summary.Year, index + 1, 1);

    /// <summary>How far the highest month was above the average (0.25 for a quarter); null when it wasn't above it.</summary>
    public decimal? AboveAverage =>
        Highest is { } highest && Average is { } average && YearFigures.Share(MonthSpent[highest] - average, average) is { } over && over > 0 ? over : null;

    /// <summary>What was saved of what came in; null without income.</summary>
    public decimal? SavedShare => YearFigures.Share(Saved, Income);

    /// <summary>
    /// «Gasto por mes»: each month's bar, its spending categories that spent stacked (in the table's order), as tall as
    /// what they spent of the busiest bar's (<see cref="ChartTop"/>), so the tallest fills the chart; each segment its
    /// part of the bar. A category that got money back that month has no segment (the bar's total still nets it).
    /// </summary>
    public IReadOnlyList<YearBar> Bars =>
        [.. Enumerable.Range(0, 12).Select(i =>
        {
            var spent = Categories.Where(c => YearFigures.IsSpending(c.Category.Kind) && c.Category.Spent[i] > 0).Select(c => c.Category).ToList();
            var stacked = spent.Sum(c => c.Spent[i]);
            return new YearBar(i, MonthSpent[i], Height(stacked, ChartTop),
                [.. spent.Select(c => new YearSegment(c, c.Spent[i], c.Spent[i] / stacked, YearFigures.Share(c.Spent[i], MonthSpent[i])))]);
        })];

    /// <summary>The busiest bar's spending (what its categories that spent add up to): the chart's height; 0 when none spent.</summary>
    public decimal ChartTop =>
        Enumerable.Range(0, 12).Max(i => Categories.Where(c => YearFigures.IsSpending(c.Category.Kind) && c.Category.Spent[i] > 0).Sum(c => c.Category.Spent[i]));

    /// <summary>Where the average line sits, as a share of the chart's height; null without an average or a chart.</summary>
    public decimal? AverageHeight => Average is { } average && ChartTop > 0 && average > 0 ? Height(average, ChartTop) : null;

    /// <summary>
    /// «Ingresos, gasto y ahorro»: each month's income, spending and saving, as shares of the largest of them in the
    /// year, and the share saved of what came in.
    /// </summary>
    public IReadOnlyList<YearFlow> Flows
    {
        get
        {
            var top = Enumerable.Range(0, 12).Max(i => Math.Max(Summary.Income[i], Math.Max(MonthSpent[i], MonthSaved[i])));
            return [.. Enumerable.Range(0, 12).Select(i => new YearFlow(
                i, Summary.Income[i], MonthSpent[i], MonthSaved[i],
                Height(Summary.Income[i], top), Height(MonthSpent[i], top), Height(MonthSaved[i], top),
                YearFigures.Share(MonthSaved[i], Summary.Income[i])))];
        }
    }

    // A bar's height as a share of the chart's (0 to 1: the chart's top is the largest bar): none for nothing or less.
    private static decimal Height(decimal amount, decimal top) => amount > 0 ? amount / top : 0;

    public static YearView Of(YearSummaryResponse summary, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(summary);
        var closed = YearFigures.ClosedMonths(summary.Year, summary.BudgetStartsOn, today);
        var spending = summary.Categories.Where(c => YearFigures.IsSpending(c.Kind)).ToList();
        var savings = summary.Categories.Where(c => !YearFigures.IsSpending(c.Kind)).ToList();
        decimal[] monthSpent = [.. Enumerable.Range(0, 12).Select(i => spending.Sum(c => c.Spent[i]))];

        // Each level's shares of the year's spending add up to 100 % (WholePercents), over what each row spent net.
        var categoryShares = Shares([.. summary.Categories.Select(c => (c.CategoryId, c.Kind, c.Spent.Sum()))]);
        var conceptShares = Shares([.. summary.Categories.SelectMany(c => c.Concepts.Select(k => (k.ConceptId, c.Kind, k.Spent.Sum())))]);
        var rubroShares = Shares([.. summary.Categories.SelectMany(c => c.Concepts.SelectMany(k => k.Rubros.Select(r => (r.RubroId, c.Kind, r.Spent.Sum()))))]);

        return new YearView(
            Summary: summary,
            Closed: closed,
            InProgress: today.Year == summary.Year ? today.Month - 1 : null,
            MonthSpent: monthSpent,
            Spent: monthSpent.Sum(),
            Saved: savings.Sum(c => c.Spent.Sum()),
            Income: summary.Income.Sum(),
            HasSavings: savings.Count > 0,
            Average: YearFigures.Average(monthSpent, closed),
            Highest: YearFigures.Highest(monthSpent, closed),
            StartsLater: closed.Count == 0 && summary.BudgetStartsOn is { } start && start > new DateOnly(summary.Year, 1, 1) ? start : null,
            HasShares: categoryShares.Values.Any(s => s != NoShare),
            MonthSaved: [.. Enumerable.Range(0, 12).Select(i => savings.Sum(c => c.Spent[i]))],
            Categories: [.. summary.Categories.Select(c => new YearCategory(
                c,
                Row(c.CategoryId, c.Name, c.Archived, YearRowLevel.Category, c.Spent, categoryShares[c.CategoryId]),
                [.. c.Concepts.SelectMany(k => (IEnumerable<YearRow>)[
                    Row(k.ConceptId, k.Name, k.Archived, YearRowLevel.Concept, k.Spent, conceptShares[k.ConceptId]),
                    .. k.Rubros.Select(r => Row(r.RubroId, r.Name, r.Archived, YearRowLevel.Rubro, r.Spent, rubroShares[r.RubroId])),
                ])]))]);

        YearRow Row(Guid key, string name, bool archived, YearRowLevel level, IReadOnlyList<decimal> months, string share) =>
            new(key, name, archived, level, months, months.Sum(), YearFigures.Average(months, closed), months.Max(), share);
    }

    /// <summary>How a row with no share of spending reads (savings, or one that spent nothing net).</summary>
    public const string NoShare = "—";

    // Each row's whole percentage of its level's spending, by its id; «—» for one that counts none (YearFigures.CountedSpending).
    private static Dictionary<Guid, string> Shares(IReadOnlyList<(Guid Id, Domain.Categories.CategoryKind Kind, decimal Total)> rows)
    {
        var counted = rows.Select(r => YearFigures.CountedSpending(r.Kind, r.Total)).ToList();
        var percents = WholePercents.Of(counted);
        var whole = counted.Sum();
        return rows.Select((r, i) => (r.Id, Share: counted[i] > 0 ? WholePercents.Text(percents[i], counted[i], whole) : NoShare))
            .ToDictionary(r => r.Id, r => r.Share);
    }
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

/// <summary>A month's bar in «Gasto por mes»: its spending (net), its height (0 to 1 of the chart), and a segment per category that spent.</summary>
public sealed record YearBar(int Month, decimal Total, decimal Height, IReadOnlyList<YearSegment> Segments);

/// <summary>A category's part of a month's bar: what it spent, its part of the bar (0 to 1) and its share of the month's spending.</summary>
public sealed record YearSegment(CategoryYearResponse Category, decimal Amount, decimal Part, decimal? ShareOfMonth);

/// <summary>A month in «Ingresos, gasto y ahorro»: what came in, was spent and saved, their heights (0 to 1), and the share saved.</summary>
public sealed record YearFlow(int Month, decimal Income, decimal Spent, decimal Saved, decimal IncomeHeight, decimal SpentHeight, decimal SavedHeight, decimal? SavedShare);
