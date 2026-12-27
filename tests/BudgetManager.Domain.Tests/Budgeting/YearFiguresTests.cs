using BudgetManager.Domain.Budgeting;
using BudgetManager.Domain.Categories;

namespace BudgetManager.Domain.Tests.Budgeting;

/// <summary>What «Resumen»'s year view works out (D34, #153). Amounts are made up (D12).</summary>
public class YearFiguresTests
{
    private static readonly DateOnly MidOctober = new(2026, 10, 15);

    [Theory]
    [InlineData(CategoryKind.Spending, true)]
    [InlineData(CategoryKind.Fund, true)]
    [InlineData(CategoryKind.Savings, false)]
    public void Savings_is_not_spending(CategoryKind kind, bool spending) => Assert.Equal(spending, YearFigures.IsSpending(kind));

    [Theory]
    [InlineData(CategoryKind.Spending, 150, 150)]
    [InlineData(CategoryKind.Fund, 150, 150)]
    [InlineData(CategoryKind.Savings, 150, 0)]   // put away, not spent
    [InlineData(CategoryKind.Spending, -20, 0)]  // got more back than it spent
    [InlineData(CategoryKind.Spending, 0, 0)]
    public void A_share_of_spending_counts_what_was_spent_net(CategoryKind kind, int total, int counted) =>
        Assert.Equal(counted, YearFigures.CountedSpending(kind, total));

    [Fact]
    public void In_october_the_closed_months_are_january_to_september() =>
        Assert.Equal([0, 1, 2, 3, 4, 5, 6, 7, 8], YearFigures.ClosedMonths(2026, new(2026, 1, 1), MidOctober));

    [Fact]
    public void The_closed_months_start_with_the_budget_or_in_january_without_one()
    {
        Assert.Equal([3, 4, 5, 6, 7, 8], YearFigures.ClosedMonths(2026, new(2026, 4, 1), MidOctober));
        Assert.Equal([0, 1, 2, 3, 4, 5, 6, 7, 8], YearFigures.ClosedMonths(2026, null, MidOctober));
        Assert.Equal([0, 1, 2, 3, 4, 5, 6, 7, 8], YearFigures.ClosedMonths(2026, new(2025, 6, 1), MidOctober)); // started the year before
    }

    [Fact]
    public void A_past_year_counts_all_its_months_and_a_coming_one_none()
    {
        Assert.Equal(12, YearFigures.ClosedMonths(2025, new(2025, 1, 1), MidOctober).Count);
        Assert.Equal([11], YearFigures.ClosedMonths(2025, new(2025, 12, 1), new(2026, 1, 1))); // December closed on New Year's Day
        Assert.Empty(YearFigures.ClosedMonths(2027, null, MidOctober));
        Assert.Empty(YearFigures.ClosedMonths(2026, new(2026, 10, 1), MidOctober)); // only the month in progress
        Assert.Empty(YearFigures.ClosedMonths(2026, new(2027, 1, 1), MidOctober)); // the budget starts later
    }

    [Fact]
    public void The_average_and_the_highest_month_count_only_the_closed_months()
    {
        decimal[] months = [100m, 300m, 200m, 300m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 900m];
        int[] counted = [0, 1, 2, 3];

        Assert.Equal(225m, YearFigures.Average(months, counted));
        Assert.Equal(1, YearFigures.Highest(months, counted)); // the first of the tie; December, in progress, isn't counted
        Assert.Null(YearFigures.Average(months, []));
        Assert.Null(YearFigures.Highest(months, []));
    }

    [Fact]
    public void No_month_is_the_highest_when_none_spent_anything()
    {
        Assert.Null(YearFigures.Highest([0m, 0m, -5m, .. new decimal[9]], [0, 1, 2]));
        Assert.Equal(1, YearFigures.Highest([0m, 1m, .. new decimal[10]], [0, 1, 2]));
    }

    [Fact]
    public void Budget_vs_actual_sums_the_closed_months_and_a_month_is_over_when_it_ended_short_by_half_a_peso()
    {
        decimal[] targets = [100m, 100m, 100m, 100m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 100m];
        decimal[] remaining = [-0.49m, -0.5m, 30m, -200m, 5m, 0m, 0m, 0m, 0m, 0m, 0m, -900m];
        int[] counted = [0, 1, 2, 3, 4, 5];

        Assert.Equal(400m, YearFigures.Sum(targets, counted));
        Assert.Equal(2, YearFigures.MonthsShort(remaining, counted)); // February and April; not January (49 cents), nor December (in progress)
        Assert.False(YearFigures.EndsShort(remaining, counted)); // June ended with 0
        Assert.True(YearFigures.EndsShort(remaining, [0, 1, 2, 3]));
        Assert.False(YearFigures.EndsShort(remaining, []));
        Assert.Equal(0, YearFigures.MonthsShort(remaining, []));
    }

    [Theory]
    [InlineData(CategoryKind.Spending, 100, 0, -0.5, true, YearPlanStatus.Over)]
    [InlineData(CategoryKind.Fund, 0, 0, -0.5, true, YearPlanStatus.Over)]          // short without a plan: still over
    [InlineData(CategoryKind.Spending, 100, 0, -0.49, true, YearPlanStatus.Within)]
    [InlineData(CategoryKind.Fund, 0, 50, 0, true, YearPlanStatus.Within)]          // no plan, but money carried in
    [InlineData(CategoryKind.Fund, 0, 50, 0, false, YearPlanStatus.NoBudget)]       // no budget saved: nothing was carried
    [InlineData(CategoryKind.Fund, 0, 0, 0, true, YearPlanStatus.NoBudget)]
    [InlineData(CategoryKind.Savings, 100, 0, -900, true, YearPlanStatus.Target)]   // savings isn't judged by what was left
    [InlineData(CategoryKind.Savings, 0, 50, 0, true, YearPlanStatus.NoTarget)]
    public void A_plan_reads_over_when_its_last_closed_month_ended_short(CategoryKind kind, double plan, double spentInJanuary, double november, bool budgeted, YearPlanStatus status)
    {
        decimal[] targets = [(decimal)plan, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m];
        decimal[] spent = [(decimal)spentInJanuary, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m];
        decimal[] remaining = [-900m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, (decimal)november, -900m];

        Assert.Equal(status, YearFigures.PlanStatus(kind, targets, remaining, spent, [.. Enumerable.Range(0, 11)], budgeted));
    }

    [Fact]
    public void A_category_is_measured_against_what_it_had_or_a_savings_one_against_its_target()
    {
        decimal[] targets = [100m, 100m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m];
        decimal[] remaining = [30m, 80m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m];
        decimal[] spent = [100m, 50m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m];
        int[] counted = [0, 1];

        Assert.Equal(230m, YearFigures.MeasuredAgainst(CategoryKind.Fund, targets, remaining, spent, counted, budgeted: true)); // 80 left + 150 spent: it brought 30
        Assert.Equal(0m, YearFigures.MeasuredAgainst(CategoryKind.Spending, targets, remaining, spent, counted, budgeted: false));
        Assert.Equal(200m, YearFigures.MeasuredAgainst(CategoryKind.Savings, targets, remaining, spent, counted, budgeted: true));
    }

    [Fact]
    public void What_was_available_is_what_was_left_at_the_last_counted_month_plus_what_was_spent()
    {
        decimal[] remaining = [500m, -100m, 300m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, -9_000m];
        decimal[] spent = [100m, 600m, 50m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 9_000m];

        Assert.Equal(1_050m, YearFigures.Available(remaining, spent, [0, 1, 2])); // March's 300 left + 750 spent
        Assert.Equal(-100m + 700m, YearFigures.Available(remaining, spent, [0, 1])); // February ended short
        Assert.Equal(0m, YearFigures.Available(remaining, spent, []));
    }

    [Fact]
    public void A_savings_month_with_a_target_met_it_as_inicio_says_within_half_a_peso()
    {
        decimal[] targets = [100m, 100m, 100m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 100m];
        decimal[] saved = [99.6m, 99.5m, 150m, 0m, 5m, 0m, 0m, 0m, 0m, 0m, 0m, 100m];
        int[] counted = [0, 1, 2, 3, 4];

        Assert.Equal(2, YearFigures.MonthsMet(saved, targets, counted)); // January (40 cents short shows as $ 0) and March; February is 50 cents short
        Assert.Equal(3, YearFigures.MonthsWithTarget(targets, counted)); // April and May had none
    }

    [Fact]
    public void The_top_are_the_largest_above_0_ties_in_their_order()
    {
        decimal[] totals = [50m, 200m, 0m, 200m, -10m, 100m];

        Assert.Equal([1, 3, 5], YearFigures.Top(totals, 3));
        Assert.Equal([1, 3, 5, 0], YearFigures.Top(totals, 8)); // none at 0 or less
        Assert.Empty(YearFigures.Top(totals, 0));
    }

    [Fact]
    public void A_share_is_of_a_whole_there_is()
    {
        Assert.Equal(0.25m, YearFigures.Share(250m, 1_000m));
        Assert.Equal(-0.1m, YearFigures.Share(-100m, 1_000m)); // refunds can make a part negative
        Assert.Null(YearFigures.Share(250m, 0m));
        Assert.Null(YearFigures.Share(250m, -1m));
    }

    [Fact]
    public void The_figures_are_required()
    {
        Assert.Equal("months", Assert.Throws<ArgumentNullException>(() => YearFigures.Average(null!, [])).ParamName);
        Assert.Equal("counted", Assert.Throws<ArgumentNullException>(() => YearFigures.Average([], null!)).ParamName);
        Assert.Equal("months", Assert.Throws<ArgumentNullException>(() => YearFigures.Highest(null!, [])).ParamName);
        Assert.Equal("counted", Assert.Throws<ArgumentNullException>(() => YearFigures.Highest([], null!)).ParamName);
        Assert.Equal("months", Assert.Throws<ArgumentNullException>(() => YearFigures.Sum(null!, [])).ParamName);
        Assert.Equal("counted", Assert.Throws<ArgumentNullException>(() => YearFigures.Sum([], null!)).ParamName);
        Assert.Equal("remaining", Assert.Throws<ArgumentNullException>(() => YearFigures.MonthsShort(null!, [])).ParamName);
        Assert.Equal("counted", Assert.Throws<ArgumentNullException>(() => YearFigures.MonthsShort([], null!)).ParamName);
        Assert.Equal("remaining", Assert.Throws<ArgumentNullException>(() => YearFigures.EndsShort(null!, [])).ParamName);
        Assert.Equal("counted", Assert.Throws<ArgumentNullException>(() => YearFigures.EndsShort([], null!)).ParamName);
        Assert.Equal("targets", Assert.Throws<ArgumentNullException>(() => YearFigures.MonthsWithTarget(null!, [])).ParamName);
        Assert.Equal("remaining", Assert.Throws<ArgumentNullException>(() => YearFigures.PlanStatus(CategoryKind.Spending, [], null!, [], [], budgeted: true)).ParamName);
        Assert.Equal("remaining", Assert.Throws<ArgumentNullException>(() => YearFigures.Available(null!, [], [])).ParamName);
        Assert.Equal("spent", Assert.Throws<ArgumentNullException>(() => YearFigures.Available([], null!, [])).ParamName);
        Assert.Equal("counted", Assert.Throws<ArgumentNullException>(() => YearFigures.Available([], [], null!)).ParamName);
        Assert.Equal("counted", Assert.Throws<ArgumentNullException>(() => YearFigures.MonthsWithTarget([], null!)).ParamName);
        Assert.Equal("saved", Assert.Throws<ArgumentNullException>(() => YearFigures.MonthsMet(null!, [], [])).ParamName);
        Assert.Equal("targets", Assert.Throws<ArgumentNullException>(() => YearFigures.MonthsMet([], null!, [])).ParamName);
        Assert.Equal("counted", Assert.Throws<ArgumentNullException>(() => YearFigures.MonthsMet([], [], null!)).ParamName);
        Assert.Equal("totals", Assert.Throws<ArgumentNullException>(() => YearFigures.Top(null!, 1)).ParamName);
    }
}
