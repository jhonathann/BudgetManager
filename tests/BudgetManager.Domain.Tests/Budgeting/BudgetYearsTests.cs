using BudgetManager.Domain.Budgeting;

namespace BudgetManager.Domain.Tests.Budgeting;

/// <summary>Which categories a year lists (D34, #153). Shares are made up (D12).</summary>
public class BudgetYearsTests
{
    [Theory]
    [InlineData(0.25, false, true)]  // a share in force
    [InlineData(0, true, true)]      // movements
    [InlineData(0, false, false)]    // neither: only a balance carried through the year
    public void A_year_lists_a_category_with_a_share_or_movements_in_any_month(double share, bool hadMovements, bool listed)
    {
        (decimal, bool)[] months = [.. Enumerable.Repeat((0m, false), 11), ((decimal)share, hadMovements)];

        Assert.Equal(listed, BudgetYears.Listed(months));
    }

    [Fact]
    public void The_months_are_required() =>
        Assert.Throws<ArgumentNullException>(() => BudgetYears.Listed(null!));
}
