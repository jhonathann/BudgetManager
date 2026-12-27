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
internal sealed record YearView(
    YearSummaryResponse Summary, IReadOnlyList<int> Closed, int? InProgress, IReadOnlyList<decimal> MonthSpent, decimal Spent,
    decimal Saved, decimal Income, bool HasSavings, decimal? Average, int? Highest, DateOnly? StartsLater,
    IReadOnlyList<YearCategory> Categories)
{
    /// <summary>A month of the year (0 for January), by its first day.</summary>
    public DateOnly Month(int index) => new(Summary.Year, index + 1, 1);

    /// <summary>How far the highest month was above the average (0.25 for a quarter); null when it wasn't above it.</summary>
    public decimal? AboveAverage =>
        Highest is { } highest && Average is { } average && YearFigures.Share(MonthSpent[highest] - average, average) is { } over && over > 0 ? over : null;

    public static YearView Of(YearSummaryResponse summary, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(summary);
        var closed = YearFigures.ClosedMonths(summary.Year, summary.BudgetStartsOn, today);
        var spending = summary.Categories.Where(c => YearFigures.IsSpending(c.Kind)).ToList();
        var savings = summary.Categories.Where(c => !YearFigures.IsSpending(c.Kind)).ToList();
        decimal[] monthSpent = [.. Enumerable.Range(0, 12).Select(i => spending.Sum(c => c.Spent[i]))];
        var january = new DateOnly(summary.Year, 1, 1);

        // Each level's shares of the year's spending add up to 100 % (WholePercents); savings has none.
        var categoryShares = Shares(summary.Categories.Select(c => (c.Kind, c.Spent.Sum())).ToList());
        var concepts = summary.Categories.SelectMany(c => c.Concepts.Select(k => (Category: c, Concept: k))).ToList();
        var conceptShares = Shares(concepts.Select(k => (k.Category.Kind, k.Concept.Spent.Sum())).ToList());
        var rubros = concepts.SelectMany(k => k.Concept.Rubros.Select(r => (k.Category, Rubro: r))).ToList();
        var rubroShares = Shares(rubros.Select(r => (r.Category.Kind, r.Rubro.Spent.Sum())).ToList());

        return new YearView(
            summary, closed, today.Year == summary.Year ? today.Month - 1 : null, monthSpent, monthSpent.Sum(),
            savings.Sum(c => c.Spent.Sum()), summary.Income.Sum(), savings.Count > 0,
            YearFigures.Average(monthSpent, closed), YearFigures.Highest(monthSpent, closed),
            closed.Count == 0 && summary.BudgetStartsOn is { } start && start > january ? start : null,
            [.. summary.Categories.Select((c, i) => new YearCategory(
                c,
                Row(c.CategoryId, c.Name, c.Archived, 0, c.Spent, categoryShares[i]),
                [.. c.Concepts.SelectMany(k => (IEnumerable<YearRow>)[
                    Row(k.ConceptId, k.Name, k.Archived, 1, k.Spent, conceptShares[concepts.FindIndex(x => x.Concept == k)]),
                    .. k.Rubros.Select(r => Row(r.RubroId, r.Name, r.Archived, 2, r.Spent, rubroShares[rubros.FindIndex(x => x.Rubro == r)])),
                ])]))]);

        YearRow Row(Guid key, string name, bool archived, int level, IReadOnlyList<decimal> months, string share) =>
            new(key, name, archived, level, months, months.Sum(), YearFigures.Average(months, closed), months.Max(), share);
    }

    // Each spending row's whole percentage of the level's spending (those that got money back count as none); «—» for savings.
    private static string[] Shares(IReadOnlyList<(Domain.Categories.CategoryKind Kind, decimal Total)> rows)
    {
        var counted = rows.Select(r => YearFigures.IsSpending(r.Kind) ? Math.Max(r.Total, 0) : 0).ToList();
        var percents = WholePercents.Of(counted);
        var whole = counted.Sum();
        return [.. rows.Select((r, i) => YearFigures.IsSpending(r.Kind) && whole > 0 ? WholePercents.Text(percents[i], counted[i], whole) : "—")];
    }
}

/// <summary>A category's rows: its own, then (opened) each concept's followed by its rubros'.</summary>
internal sealed record YearCategory(CategoryYearResponse Category, YearRow Row, IReadOnlyList<YearRow> Details);

/// <summary>
/// One row of the table: what it is (<see cref="Level"/> 0 a category, 1 a concept, 2 a rubro), its twelve months, its
/// total, average over the closed months, busiest month's amount, and share of the year's spending as it reads.
/// </summary>
internal sealed record YearRow(Guid Key, string Name, bool Archived, int Level, IReadOnlyList<decimal> Months, decimal Total, decimal? Average, decimal Busiest, string Share);
