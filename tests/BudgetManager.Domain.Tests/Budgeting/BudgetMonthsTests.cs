using BudgetManager.Domain.Budgeting;

namespace BudgetManager.Domain.Tests.Budgeting;

/// <summary>Which months the budget covers and which categories a month lists (#26). Shares are made up (D12).</summary>
public class BudgetMonthsTests
{
    private static readonly Guid Food = Guid.CreateVersion7();
    private static readonly DateOnly October = new(2026, 10, 1);
    private static readonly DateOnly November = new(2026, 11, 1);
    private static readonly DateOnly December = new(2026, 12, 1);

    private static readonly BudgetAllocation[] Saved =
    [
        new() { Month = December, CategoryId = Food, Share = 0.5m },
        new() { Month = October, CategoryId = Food, Share = 0.4m },
    ];

    [Fact]
    public void The_budget_starts_at_the_first_month_with_saved_shares()
    {
        Assert.Equal(October, BudgetMonths.Start(Saved));
        Assert.Null(BudgetMonths.Start([]));
        Assert.Throws<ArgumentNullException>(() => BudgetMonths.Start(null!));
    }

    [Fact]
    public void The_series_runs_from_the_start_with_the_shares_in_force_each_month()
    {
        var months = BudgetMonths.Series(Saved, new(2027, 1, 1));

        Assert.Equal([October, November, December, new(2027, 1, 1)], months.Select(m => m.Month));
        Assert.Equal([0.4m, 0.4m, 0.5m, 0.5m], months.Select(m => m.Shares[Food]));
    }

    [Fact]
    public void The_series_includes_the_start_month_itself()
    {
        var months = BudgetMonths.Series(Saved, October);

        Assert.Equal([October], months.Select(m => m.Month));
    }

    [Fact]
    public void Before_the_budget_starts_or_without_one_there_is_no_series()
    {
        Assert.Empty(BudgetMonths.Series(Saved, new(2026, 9, 1)));
        Assert.Empty(BudgetMonths.Series([], December));
    }

    [Theory]
    //          month   created  archived share  remaining had movements  listed
    [InlineData("2026-12", "2026-12", false, "0", "0", false, true)]   // existed by then
    [InlineData("2026-12", "2026-11", false, "0", "0", false, true)]
    [InlineData("2026-11", "2026-12", false, "0", "500000", false, false)] // before it existed: hidden, though it carries its balance
    [InlineData("2026-11", "2026-12", false, "0.1", "0", false, true)]  // a share there
    [InlineData("2026-11", "2026-12", false, "0", "0", true, true)]     // movements there
    [InlineData("2026-12", "2026-01", true, "0", "20000", false, true)] // archived with a balance
    [InlineData("2026-12", "2026-01", true, "0", "-30000", false, true)] // archived and overspent
    [InlineData("2026-12", "2026-01", true, "0.2", "0", false, false)]  // archived, nothing left
    [InlineData("2026-12", "2026-01", true, "0", "0", true, true)]      // archived, movements that month
    public void A_month_lists_the_categories_that_existed_or_were_used_and_archived_ones_with_a_balance(
        string month, string created, bool archived, string share, string remaining, bool hadMovements, bool listed) =>
        Assert.Equal(listed, BudgetMonths.Listed(Month(month), Month(created), archived, Amount(share), Amount(remaining), hadMovements));

    private static DateOnly Month(string text) => DateOnly.ParseExact(text + "-01", "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    private static decimal Amount(string text) => decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
}
