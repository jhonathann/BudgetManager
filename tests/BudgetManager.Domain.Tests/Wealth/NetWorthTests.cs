using BudgetManager.Domain.Accounts;
using BudgetManager.Domain.Wealth;

namespace BudgetManager.Domain.Tests.Wealth;

public class NetWorthTests
{
    [Theory]
    [InlineData(AccountKind.Bank, false)]
    [InlineData(AccountKind.Cash, false)]
    [InlineData(AccountKind.Investment, false)]
    [InlineData(AccountKind.Pension, false)]
    [InlineData(AccountKind.CreditCard, true)] // what is spent on it is owed
    public void A_card_s_balance_is_owed_and_the_rest_is_had(AccountKind kind, bool owed)
    {
        Assert.Equal(owed, NetWorth.IsOwed(kind));
    }

    [Fact]
    public void Net_worth_is_what_the_family_has_minus_what_it_owes()
    {
        // Made-up amounts (D12).
        Assert.Equal(1_300m, NetWorth.Of([(AccountKind.Bank, 1_000m), (AccountKind.Investment, 500m), (AccountKind.CreditCard, 200m)]));
    }

    [Fact]
    public void No_accounts_is_nothing()
    {
        Assert.Equal(0m, NetWorth.Of([]));
        Assert.Throws<ArgumentNullException>(() => NetWorth.Of(null!));
    }
}
