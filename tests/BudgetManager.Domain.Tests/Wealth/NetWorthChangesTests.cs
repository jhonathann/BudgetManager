using BudgetManager.Domain.Wealth;

namespace BudgetManager.Domain.Tests.Wealth;

public class NetWorthChangesTests
{
    // Net worth at each month's end, $ 10 more each month (made-up amounts, D12).
    private static (DateOnly, decimal)[] Rising(DateOnly first, int count) =>
        [.. Enumerable.Range(0, count).Select(i => (first.AddMonths(i), 100m + (i * 10m)))];

    [Fact]
    public void Twelve_months_compares_with_a_year_ago_and_charts_the_12_since()
    {
        var changes = NetWorthChanges.Of(Rising(new(2025, 1, 1), 27), NetWorthPeriod.TwelveMonths); // to March 2027

        Assert.Equal((10m, 120m, (DateOnly?)new DateOnly(2026, 3, 1), false), (changes.MonthChange, changes.PeriodChange, changes.ComparedWith, changes.Shortened));
        Assert.Equal((new DateOnly(2026, 4, 1), new DateOnly(2027, 3, 1), 12), (changes.Chart[0].Month, changes.Chart[^1].Month, changes.Chart.Count));
    }

    [Fact]
    public void This_year_compares_with_last_december_and_charts_from_january()
    {
        var changes = NetWorthChanges.Of(Rising(new(2025, 1, 1), 27), NetWorthPeriod.ThisYear);

        Assert.Equal((30m, (DateOnly?)new DateOnly(2026, 12, 1), false), (changes.PeriodChange, changes.ComparedWith, changes.Shortened));
        Assert.Equal([new DateOnly(2027, 1, 1), new DateOnly(2027, 2, 1), new DateOnly(2027, 3, 1)], changes.Chart.Select(p => p.Month));
    }

    [Fact]
    public void Everything_compares_with_the_first_month_and_charts_them_all()
    {
        var changes = NetWorthChanges.Of(Rising(new(2025, 1, 1), 27), NetWorthPeriod.All);

        Assert.Equal((260m, (DateOnly?)new DateOnly(2025, 1, 1), true), (changes.PeriodChange, changes.ComparedWith, changes.Shortened));
        Assert.Equal(27, changes.Chart.Count);
        Assert.Equal((null, 10m), (changes.Chart[0].Change, changes.Chart[1].Change)); // the first month has nothing before it
    }

    [Fact]
    public void A_history_shorter_than_the_period_compares_with_its_first_month()
    {
        var changes = NetWorthChanges.Of(Rising(new(2026, 3, 1), 10), NetWorthPeriod.TwelveMonths); // March to December

        Assert.Equal((90m, (DateOnly?)new DateOnly(2026, 3, 1), true, 10), (changes.PeriodChange, changes.ComparedWith, changes.Shortened, changes.Chart.Count));
    }

    [Fact]
    public void One_month_has_no_change_and_no_months_have_nothing()
    {
        var one = NetWorthChanges.Of([(new DateOnly(2026, 12, 1), 100m)], NetWorthPeriod.TwelveMonths);
        var none = NetWorthChanges.Of([], NetWorthPeriod.All);

        Assert.Equal(((decimal?)null, (decimal?)null, (DateOnly?)null, false, 1), (one.MonthChange, one.PeriodChange, one.ComparedWith, one.Shortened, one.Chart.Count));
        Assert.Equal(((decimal?)null, (decimal?)null, (DateOnly?)null, false, 0), (none.MonthChange, none.PeriodChange, none.ComparedWith, none.Shortened, none.Chart.Count));
    }

    [Fact]
    public void Its_months_are_required()
    {
        Assert.Throws<ArgumentNullException>(() => NetWorthChanges.Of(null!, NetWorthPeriod.All));
    }
}
