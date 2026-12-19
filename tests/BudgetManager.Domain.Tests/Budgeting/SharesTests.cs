using BudgetManager.Domain.Budgeting;
using BudgetManager.Domain.Refusals;

namespace BudgetManager.Domain.Tests.Budgeting;

public class SharesTests
{
    [Theory]
    [InlineData("0")]
    [InlineData("0.0001")]
    [InlineData("0.3525")]
    [InlineData("1")]
    public void A_percentage_from_0_to_100_with_2_decimals_is_a_share(string typed)
    {
        var share = decimal.Parse(typed, System.Globalization.CultureInfo.InvariantCulture);

        Assert.True(Shares.IsValid(share));
        Assert.Equal(share, Shares.Valid(share, "shares"));
    }

    [Theory]
    [InlineData("-0.0001")]
    [InlineData("1.0001")]
    [InlineData("0.35255")]
    public void Anything_else_is_refused_at_its_field(string typed)
    {
        var share = decimal.Parse(typed, System.Globalization.CultureInfo.InvariantCulture);

        Assert.False(Shares.IsValid(share));
        var refusal = Assert.Throws<InvalidValueException>(() => Shares.Valid(share, "shares"));
        Assert.Equal("shares", refusal.Field);
    }
}
