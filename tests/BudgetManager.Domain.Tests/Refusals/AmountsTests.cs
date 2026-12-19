using BudgetManager.Domain.Refusals;

namespace BudgetManager.Domain.Tests.Refusals;

// All amounts are made up (decision D12).
public class AmountsTests
{
    [Theory]
    [InlineData("0")]
    [InlineData("1250000.5")]
    [InlineData("-300000.25")] // an opening balance can be overspent
    [InlineData("999999999999.99")]
    [InlineData("-999999999999.99")]
    public void An_amount_with_two_decimals_and_twelve_digits_is_kept(string typed)
    {
        var amount = decimal.Parse(typed, System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal(amount, Amounts.Valid(amount, "openingBalance"));
        Assert.True(Amounts.IsValid(amount));
    }

    [Theory]
    [InlineData("0.001")]
    [InlineData("1000000000000")]
    [InlineData("-1000000000000")]
    [InlineData("999999999999.991")]
    public void Too_many_decimals_or_digits_are_refused_naming_the_field(string typed)
    {
        var amount = decimal.Parse(typed, System.Globalization.CultureInfo.InvariantCulture);

        Assert.False(Amounts.IsValid(amount));
        var refusal = Assert.Throws<InvalidValueException>(() => Amounts.Valid(amount, "openingBalance"));

        Assert.Equal(("openingBalance", "An amount has at most 2 decimals and 12 digits before them."), (refusal.Field, refusal.Message));
    }
}
