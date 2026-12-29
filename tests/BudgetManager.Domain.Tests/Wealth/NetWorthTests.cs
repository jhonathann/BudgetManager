using BudgetManager.Domain.Accounts;
using BudgetManager.Domain.Wealth;

namespace BudgetManager.Domain.Tests.Wealth;

public class NetWorthTests
{
    [Theory]
    [MemberData(nameof(Kinds))]
    public void A_card_s_balance_and_a_debt_are_owed_and_the_rest_is_had(AccountKind kind, bool owed)
    {
        Assert.Equal(owed, NetWorth.IsOwed(kind));
    }

    [Fact]
    public void Every_kind_is_classed_as_owed_or_had()
    {
        // A new kind fails this until someone decides whether it is owed.
        Assert.Equal(Enum.GetValues<AccountKind>().Order(), Kinds.Select(row => row.Data.Item1).Order());
    }

    [Fact]
    public void Net_worth_is_what_the_family_has_minus_what_it_owes()
    {
        // Made-up amounts (D12), each account's latest record after that day's contribution.
        (AccountKind, AccountRecord)[] accounts = [(AccountKind.Bank, Latest(900m, 100m)), (AccountKind.Investment, Latest(500m, 0m)), (AccountKind.CreditCard, Latest(200m, 0m))];

        Assert.Equal(1_300m, NetWorth.Of(accounts));
    }

    [Fact]
    public void No_accounts_is_nothing()
    {
        Assert.Equal(0m, NetWorth.Of([]));
    }

    [Fact]
    public void Its_accounts_are_required()
    {
        Assert.Throws<ArgumentNullException>(() => NetWorth.Of(null!));
    }

    public static readonly TheoryData<AccountKind, bool> Kinds = new()
    {
        { AccountKind.Bank, false },
        { AccountKind.Cash, false },
        { AccountKind.Investment, false },
        { AccountKind.Pension, false },
        { AccountKind.Savings, false },
        { AccountKind.Asset, false }, // a value the family sets
        { AccountKind.CreditCard, true }, // what is spent on it is owed
        { AccountKind.Debt, true }, // what is owed
    };

    private static AccountRecord Latest(decimal valueBefore, decimal contribution) => new(new DateOnly(2026, 1, 1), valueBefore, contribution);
}
