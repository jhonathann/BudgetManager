using BudgetManager.Domain.Accounts;
using BudgetManager.Domain.Wealth;

namespace BudgetManager.Domain.Tests.Wealth;

public class AccountGroupsTests
{
    public static readonly TheoryData<AccountKind, AccountGroup> Groups = new()
    {
        { AccountKind.Bank, AccountGroup.Available },
        { AccountKind.Cash, AccountGroup.Available },
        { AccountKind.Savings, AccountGroup.Savings },
        { AccountKind.Investment, AccountGroup.Investments },
        { AccountKind.Pension, AccountGroup.Pensions },
        { AccountKind.Asset, AccountGroup.Assets },
        { AccountKind.CreditCard, AccountGroup.Debts },
        { AccountKind.Debt, AccountGroup.Debts },
    };

    [Theory]
    [MemberData(nameof(Groups))]
    public void Each_kind_is_listed_in_its_group(AccountKind kind, AccountGroup group)
    {
        Assert.Equal(group, AccountGroups.Of(kind));
    }

    [Fact]
    public void Every_kind_has_a_group()
    {
        // A new kind fails this until someone decides where it is listed.
        Assert.Equal(Enum.GetValues<AccountKind>().Order(), Groups.Select(row => row.Data.Item1).Order());
    }

    [Fact]
    public void An_unknown_kind_is_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => AccountGroups.Of((AccountKind)99));
    }

    [Fact]
    public void The_groups_go_in_D35_s_order()
    {
        Assert.Equal(
            [AccountGroup.Available, AccountGroup.Savings, AccountGroup.Investments, AccountGroup.Pensions, AccountGroup.Assets, AccountGroup.Debts],
            AccountGroups.Ordered);
    }
}
