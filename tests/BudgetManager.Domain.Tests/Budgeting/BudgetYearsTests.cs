using BudgetManager.Domain.Budgeting;

namespace BudgetManager.Domain.Tests.Budgeting;

/// <summary>Which categories a year lists (D34, #153). Shares are made up (D12).</summary>
public class BudgetYearsTests
{
    [Theory]
    [InlineData(0.25, false, true)]  // a share in force, in any month
    [InlineData(0, true, true)]      // movements
    [InlineData(0, false, false)]    // neither: only a balance carried through the year
    public void A_year_lists_a_category_with_a_share_or_movements_in_it(double share, bool hadMovements, bool listed)
    {
        decimal[] shares = [0m, (decimal)share, .. Enumerable.Repeat(0m, 10)]; // February's

        Assert.Equal(listed, BudgetYears.Listed(shares, hadMovements));
    }

    [Fact]
    public void The_shares_are_required() =>
        Assert.Equal("shares", Assert.Throws<ArgumentNullException>(() => BudgetYears.Listed(null!, hadMovements: true)).ParamName);
}
