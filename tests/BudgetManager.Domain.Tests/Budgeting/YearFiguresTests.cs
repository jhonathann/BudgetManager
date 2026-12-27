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
    public void Budget_vs_actual_counts_the_closed_months_and_a_half_peso_over_is_over()
    {
        decimal[] targets = [100m, 100m, 100m, 100m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 100m];
        decimal[] spent = [100.49m, 100.5m, 90m, 300m, 10m, 0m, 0m, 0m, 0m, 0m, 0m, 900m];
        int[] counted = [0, 1, 2, 3, 4, 5];

        Assert.Equal((400m, 600.99m), (YearFigures.Sum(targets, counted), YearFigures.Sum(spent, counted)));
        Assert.Equal(3, YearFigures.MonthsOver(spent, targets, counted)); // February, April, and May without a target; not January (49 cents); not December (in progress)
        Assert.Equal(0, YearFigures.MonthsOver(spent, targets, []));
    }

    [Fact]
    public void A_savings_month_met_its_target_when_it_had_one_and_put_away_at_least_that()
    {
        decimal[] targets = [100m, 100m, 100m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 100m];
        decimal[] saved = [100m, 99.99m, 150m, 0m, 5m, 0m, 0m, 0m, 0m, 0m, 0m, 100m];

        Assert.Equal(2, YearFigures.MonthsMet(saved, targets, [0, 1, 2, 3, 4])); // January and March; no target in April or May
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
        Assert.Equal("spent", Assert.Throws<ArgumentNullException>(() => YearFigures.MonthsOver(null!, [], [])).ParamName);
        Assert.Equal("targets", Assert.Throws<ArgumentNullException>(() => YearFigures.MonthsOver([], null!, [])).ParamName);
        Assert.Equal("counted", Assert.Throws<ArgumentNullException>(() => YearFigures.MonthsOver([], [], null!)).ParamName);
        Assert.Equal("saved", Assert.Throws<ArgumentNullException>(() => YearFigures.MonthsMet(null!, [], [])).ParamName);
        Assert.Equal("targets", Assert.Throws<ArgumentNullException>(() => YearFigures.MonthsMet([], null!, [])).ParamName);
        Assert.Equal("counted", Assert.Throws<ArgumentNullException>(() => YearFigures.MonthsMet([], [], null!)).ParamName);
        Assert.Equal("totals", Assert.Throws<ArgumentNullException>(() => YearFigures.Top(null!, 1)).ParamName);
    }
}
