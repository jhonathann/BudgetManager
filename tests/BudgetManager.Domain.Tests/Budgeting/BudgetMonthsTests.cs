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
        Assert.Equal("saved", Assert.Throws<ArgumentNullException>(() => BudgetMonths.Start(null!)).ParamName);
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
    // opening  months (share:movements, the last asked about)  archived  remaining  listed
    [InlineData("0", "0:n,0:n", false, "0", false)]          // nothing yet: a new, empty category waits
    [InlineData("500000", "0:n,0:n", false, "500000", true)] // an opening balance: from the start
    [InlineData("0", "0:n,0.1:n", false, "0", true)]         // its first share
    [InlineData("0", "0:n,0:y", false, "-1000", true)]       // its first movements
    [InlineData("0", "0.1:n,0:n", false, "0", true)]         // a share before: still listed, never vanishes
    [InlineData("0", "0:y,0:n", false, "0", true)]           // movements before
    [InlineData("0", "0:n,0:n", true, "20000", true)]        // archived with a balance
    [InlineData("0", "0:n,0:n", true, "-30000", true)]       // archived and overspent
    [InlineData("100", "0.2:y,0.2:n", true, "0", false)]     // archived, nothing left, no movements this month
    [InlineData("0", "0:n,0:y", true, "0", true)]            // archived, movements this month
    public void A_month_lists_active_categories_once_they_hold_anything_and_archived_ones_with_a_balance(
        string opening, string months, bool archived, string remaining, bool listed) =>
        Assert.Equal(listed, BudgetMonths.Listed(Amount(opening), Months(months), archived, Amount(remaining)));

    [Fact]
    public void Listing_needs_the_months_up_to_the_one_asked_about()
    {
        Assert.Equal("months", Assert.Throws<ArgumentNullException>(() => BudgetMonths.Listed(0m, null!, archived: false, 0m)).ParamName);
        Assert.Equal("months", Assert.Throws<ArgumentException>(() => BudgetMonths.Listed(0m, [], archived: false, 0m)).ParamName);
    }

    private static List<(decimal, bool)> Months(string text) =>
        [.. text.Split(',').Select(m => m.Split(':')).Select(p => (Amount(p[0]), p[1] == "y"))];

    private static decimal Amount(string text) => decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
}
