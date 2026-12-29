using BudgetManager.Domain.Accounts;
using BudgetManager.Domain.Wealth;

namespace BudgetManager.Domain.Tests.Wealth;

public class AccountRulesTests
{
    [Theory]
    [InlineData(AccountKind.Investment, true)]
    [InlineData(AccountKind.Savings, true)]
    [InlineData(AccountKind.Bank, true)]
    [InlineData(AccountKind.Debt, false)]
    [InlineData(AccountKind.CreditCard, false)]
    public void Only_what_the_family_has_can_be_followed_or_get_a_fixed_contribution(AccountKind kind, bool held)
    {
        Assert.Equal(held, AccountRules.IsHeld(kind));
    }

    [Fact]
    public void An_account_is_archived_only_once_its_latest_value_is_0_or_with_no_record()
    {
        Assert.True(AccountRules.CanArchive([]));
        Assert.True(AccountRules.CanArchive([Record(1, 0m, 1_000m), Record(2, 1_050m, -1_050m)])); // all taken out
        Assert.False(AccountRules.CanArchive([Record(2, 0m, 0m), Record(1, 1_000m, 0m), Record(3, 5m, 0m)])); // the latest by date holds money
        Assert.False(AccountRules.CanArchive([Record(1, 0m, 0m), Record(2, 0m, 0.01m)])); // a cent is still something
    }

    private static AccountRecord Record(int month, decimal valueBefore, decimal contribution) => new(new DateOnly(2026, month, 1), valueBefore, contribution);
}
