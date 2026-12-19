using BudgetManager.Domain.Budgeting;
using BudgetManager.Domain.Refusals;

namespace BudgetManager.Domain.Tests.Budgeting;

// All amounts are made up (decision D12).
public class IncomeAmountsTests
{
    [Theory]
    [InlineData("0.01")]
    [InlineData("4500000")]
    [InlineData("999999999999.99")]
    public void A_positive_valid_amount_is_an_income(string typed)
    {
        var amount = decimal.Parse(typed, System.Globalization.CultureInfo.InvariantCulture);

        Assert.True(IncomeAmounts.IsValid(amount));
        Assert.Equal(amount, IncomeAmounts.Valid(amount, "amount"));
    }

    [Theory]
    [InlineData("0", "An income is more than 0.")]
    [InlineData("-50000", "An income is more than 0.")]
    [InlineData("1000.555", "An amount has at most 2 decimals and 12 digits before them.")]
    [InlineData("-1000.555", "An amount has at most 2 decimals and 12 digits before them.")]
    public void Anything_else_is_refused_at_its_field(string typed, string message)
    {
        var amount = decimal.Parse(typed, System.Globalization.CultureInfo.InvariantCulture);

        Assert.False(IncomeAmounts.IsValid(amount));
        var refusal = Assert.Throws<InvalidValueException>(() => IncomeAmounts.Valid(amount, "amount"));
        Assert.Equal(("amount", message), (refusal.Field, refusal.Message));
    }
}
