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

    // What was left at each month's end, carried on from what was brought in (made-up figures that add up, as the API's).
    private static decimal[] Balances(decimal carriedIn, decimal[] targets, decimal[] spent)
    {
        var left = new decimal[12];
        for (var i = 0; i < 12; i++)
        {
            left[i] = (i == 0 ? carriedIn : left[i - 1]) + targets[i] - spent[i];
        }

        return left;
    }

    [Theory]
    [InlineData(CategoryKind.Spending, 100, 0, 100.5, true, 100, YearPlanStatus.Over)]  // half a peso short: over
    [InlineData(CategoryKind.Fund, 0, 0, 0.5, true, 0, YearPlanStatus.Over)]            // short without a plan, nothing to spend: still over
    [InlineData(CategoryKind.Spending, 100, 0, 100.49, true, 100, YearPlanStatus.Within)]
    [InlineData(CategoryKind.Spending, 100, -100, 0, true, 0, YearPlanStatus.Within)]    // its targets covered what it came in short: nothing left, within
    [InlineData(CategoryKind.Fund, 0, 50, 50, true, 50, YearPlanStatus.Within)]         // no plan, but money carried in
    [InlineData(CategoryKind.Fund, 0, 50, 50, false, 0, YearPlanStatus.NoBudget)]       // no budget saved: nothing was carried
    [InlineData(CategoryKind.Fund, 0, 0, -50, true, 0, YearPlanStatus.NoBudget)]        // money back, nothing to spend
    [InlineData(CategoryKind.Savings, 100, 0, 900, true, 100, YearPlanStatus.Target)]   // savings is measured against its target
    [InlineData(CategoryKind.Savings, 0, 50, 50, true, 0, YearPlanStatus.NoTarget)]
    public void A_category_is_measured_against_what_it_had_and_is_over_when_it_ended_short(
        CategoryKind kind, double januaryTarget, double carriedIn, double spentInJanuary, bool budgetSaved, double of, YearPlanStatus status)
    {
        decimal[] targets = [(decimal)januaryTarget, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m];
        decimal[] spent = [(decimal)spentInJanuary, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m];
        var remaining = budgetSaved ? Balances((decimal)carriedIn, targets, spent) : new decimal[12]; // without a budget the API sends none

        Assert.Equal(((decimal)of, status), YearFigures.Measure(kind, targets, remaining, spent, [.. Enumerable.Range(0, 11)], budgetSaved));
    }

    [Fact]
    public void What_it_had_is_what_was_left_at_the_last_counted_month_plus_what_was_spent()
    {
        decimal[] targets = [100m, 100m, 100m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m];
        decimal[] spent = [100m, 700m, 50m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 9_000m];
        var remaining = Balances(500m, targets, spent); // 500, -100, -50

        Assert.Equal(800m, YearFigures.Measure(CategoryKind.Fund, targets, remaining, spent, [0, 1, 2], budgetSaved: true).Of); // the 500 it brought + 300 of targets
        Assert.Equal((700m, YearPlanStatus.Over), YearFigures.Measure(CategoryKind.Fund, targets, remaining, spent, [0, 1], budgetSaved: true)); // February ended short
        Assert.Equal((0m, YearPlanStatus.NoBudget), YearFigures.Measure(CategoryKind.Fund, targets, remaining, spent, [], budgetSaved: true));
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
        Assert.Equal("targets", Assert.Throws<ArgumentNullException>(() => YearFigures.Measure(CategoryKind.Savings, null!, [], [], [], budgetSaved: true)).ParamName);
        Assert.Equal("remaining", Assert.Throws<ArgumentNullException>(() => YearFigures.Measure(CategoryKind.Savings, [], null!, [], [], budgetSaved: true)).ParamName);
        Assert.Equal("spent", Assert.Throws<ArgumentNullException>(() => YearFigures.Measure(CategoryKind.Savings, [], [], null!, [], budgetSaved: true)).ParamName);
        Assert.Equal("counted", Assert.Throws<ArgumentNullException>(() => YearFigures.Measure(CategoryKind.Savings, [], [], [], null!, budgetSaved: true)).ParamName);
        Assert.Equal("counted", Assert.Throws<ArgumentNullException>(() => YearFigures.MonthsWithTarget([], null!)).ParamName);
        Assert.Equal("saved", Assert.Throws<ArgumentNullException>(() => YearFigures.MonthsMet(null!, [], [])).ParamName);
        Assert.Equal("targets", Assert.Throws<ArgumentNullException>(() => YearFigures.MonthsMet([], null!, [])).ParamName);
        Assert.Equal("counted", Assert.Throws<ArgumentNullException>(() => YearFigures.MonthsMet([], [], null!)).ParamName);
        Assert.Equal("totals", Assert.Throws<ArgumentNullException>(() => YearFigures.Top(null!, 1)).ParamName);
    }
}
