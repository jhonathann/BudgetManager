using BudgetManager.Domain.Accounts;
using BudgetManager.Domain.Wealth;

namespace BudgetManager.Domain.Tests.Wealth;

public class AccountClassesTests
{
    public static readonly TheoryData<AccountKind, AccountClass> Groups = new()
    {
        { AccountKind.Bank, AccountClass.Available },
        { AccountKind.Cash, AccountClass.Available },
        { AccountKind.Savings, AccountClass.Savings },
        { AccountKind.Investment, AccountClass.Investments },
        { AccountKind.Pension, AccountClass.Pensions },
        { AccountKind.Asset, AccountClass.Assets },
        { AccountKind.CreditCard, AccountClass.Debts },
        { AccountKind.Debt, AccountClass.Debts },
    };

    [Theory]
    [MemberData(nameof(Groups))]
    public void Each_kind_is_listed_in_its_class(AccountKind kind, AccountClass group)
    {
        Assert.Equal(group, AccountClasses.Of(kind));
    }

    [Fact]
    public void Every_kind_has_a_class()
    {
        // A new kind fails this until someone decides where it is listed.
        Assert.Equal(Enum.GetValues<AccountKind>().Order(), Groups.Select(row => row.Data.Item1).Order());
    }

    [Fact]
    public void An_unknown_kind_is_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => AccountClasses.Of((AccountKind)99));
    }

    [Fact]
    public void The_classes_go_in_D35_s_order()
    {
        Assert.Equal(
            [AccountClass.Available, AccountClass.Savings, AccountClass.Investments, AccountClass.Pensions, AccountClass.Assets, AccountClass.Debts],
            AccountClasses.Ordered);
    }
}
