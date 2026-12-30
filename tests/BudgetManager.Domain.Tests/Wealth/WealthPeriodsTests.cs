using BudgetManager.Domain.Wealth;

namespace BudgetManager.Domain.Tests.Wealth;

public class WealthPeriodsTests
{
    private static readonly DateOnly[] Months = [.. Enumerable.Range(0, 15).Select(i => new DateOnly(2025, 10, 1).AddMonths(i))]; // October 2025 to December 2026

    [Fact]
    public void Each_period_is_compared_with_its_month()
    {
        var thisMonth = new DateOnly(2026, 3, 1);

        Assert.Equal(new DateOnly(2025, 3, 1), WealthPeriods.ComparedWith(thisMonth, WealthPeriod.TwelveMonths));
        Assert.Equal(new DateOnly(2025, 12, 1), WealthPeriods.ComparedWith(thisMonth, WealthPeriod.ThisYear));
        Assert.Null(WealthPeriods.ComparedWith(thisMonth, WealthPeriod.All));
    }

    [Theory]
    [InlineData(WealthPeriod.TwelveMonths, 12, 2026, 1)]
    [InlineData(WealthPeriod.ThisYear, 12, 2026, 1)]
    [InlineData(WealthPeriod.All, 15, 2025, 10)]
    public void A_period_charts_the_months_after_the_one_it_is_compared_with(WealthPeriod period, int count, int firstYear, int firstMonth)
    {
        var charted = WealthPeriods.Charted(Months, m => m, period);

        Assert.Equal(count, charted.Count);
        Assert.Equal(new DateOnly(firstYear, firstMonth, 1), charted[0]);
        Assert.Equal(new DateOnly(2026, 12, 1), charted[^1]);
    }

    [Fact]
    public void This_year_starts_in_january_even_in_january()
    {
        Assert.Equal([new DateOnly(2026, 1, 1)], WealthPeriods.Charted(Months[..4], m => m, WealthPeriod.ThisYear)); // October to January
    }

    [Fact]
    public void No_months_chart_nothing_and_its_arguments_are_required()
    {
        Assert.Empty(WealthPeriods.Charted(Array.Empty<DateOnly>(), m => m, WealthPeriod.All));
        Assert.Throws<ArgumentNullException>(() => WealthPeriods.Charted<DateOnly>(null!, m => m, WealthPeriod.All));
        Assert.Throws<ArgumentNullException>(() => WealthPeriods.Charted(Months, null!, WealthPeriod.All));
    }
}
