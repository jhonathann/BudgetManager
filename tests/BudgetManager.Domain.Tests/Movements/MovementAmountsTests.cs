using BudgetManager.Domain.Movements;
using BudgetManager.Domain.Refusals;

namespace BudgetManager.Domain.Tests.Movements;

// All amounts are made up (decision D12).
public class MovementAmountsTests
{
    [Theory]
    [InlineData("0.01")]
    [InlineData("85000")]
    [InlineData("-85000")]                // a refund
    [InlineData("999999999999.99")]
    [InlineData("-999999999999.99")]
    public void A_purchase_or_a_refund_is_a_movement(string typed)
    {
        var amount = decimal.Parse(typed, System.Globalization.CultureInfo.InvariantCulture);

        Assert.True(MovementAmounts.IsValid(amount));
        Assert.Equal(amount, MovementAmounts.Valid(amount, "amount"));
    }

    [Theory]
    [InlineData("0", "A movement isn't 0: positive for a purchase, negative for a refund.")]
    [InlineData("1000.555", "An amount has at most 2 decimals and 12 digits before them.")]
    [InlineData("-1000.555", "An amount has at most 2 decimals and 12 digits before them.")]
    public void Anything_else_is_refused_at_its_field(string typed, string message)
    {
        var amount = decimal.Parse(typed, System.Globalization.CultureInfo.InvariantCulture);

        Assert.False(MovementAmounts.IsValid(amount));
        var refusal = Assert.Throws<InvalidValueException>(() => MovementAmounts.Valid(amount, "amount"));
        Assert.Equal(("amount", message), (refusal.Field, refusal.Message));
    }
}
