using BudgetManager.Contracts.Wealth;

namespace BudgetManager.Api.Tests.Wealth;

public class DaysTests
{
    [Theory]
    [InlineData("2026-11-30", true)]
    [InlineData("30/11/2026", false)]
    [InlineData("2026-11", false)]
    [InlineData(null, false)]
    public void A_day_reads_only_as_yyyy_mm_dd(string? text, bool reads)
    {
        Assert.Equal(reads ? new DateOnly(2026, 11, 30) : null, Days.Parse(text));
    }

    [Fact]
    public void A_day_writes_as_it_reads()
    {
        Assert.Equal("2026-01-05", Days.Format(new DateOnly(2026, 1, 5)));
        Assert.Equal(new DateOnly(2026, 1, 5), Days.Parse(Days.Format(new DateOnly(2026, 1, 5))));
    }
}
