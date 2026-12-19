using BudgetManager.Contracts.Budgeting;

namespace BudgetManager.Api.Tests.Budgeting;

/// <summary>Budget months in addresses (<c>?month=</c>): written by the screens, read by the API.</summary>
public class MonthsTests
{
    [Theory]
    [InlineData("2026-12", 2026, 12)]
    [InlineData("2000-01", 2000, 1)]
    public void A_month_is_read_as_its_first_day_and_written_back_the_same(string text, int year, int month)
    {
        Assert.Equal(new DateOnly(year, month, 1), Months.Parse(text));
        Assert.Equal(text, Months.Format(new DateOnly(year, month, 28))); // any day: the month it is in
        Assert.Equal(new DateOnly(year, month, 1), Months.Of(new DateOnly(year, month, 28)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("2026-13")]
    [InlineData("2026-12-01")]
    [InlineData("diciembre")]
    public void Anything_else_is_not_a_month(string? text) => Assert.Null(Months.Parse(text));
}
