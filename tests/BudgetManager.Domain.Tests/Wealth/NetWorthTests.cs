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
        // Made-up amounts (D12), each account's latest record by date, after that day's contribution.
        (AccountKind, IEnumerable<AccountRecord>)[] accounts =
        [
            (AccountKind.Bank, [Record(1, 700m, 0m), Record(3, 900m, 100m), Record(2, 800m, 0m)]), // the latest isn't the last listed
            (AccountKind.Investment, [Record(1, 500m, 0m)]),
            (AccountKind.CreditCard, [Record(3, 200m, 0m)]),
            (AccountKind.Debt, [Record(2, 60m, -10m)]),
            (AccountKind.Cash, []), // no record yet: nothing
        ];

        Assert.Equal(1_000m + 500m - 200m - 50m, NetWorth.Of(accounts));
    }

    [Fact]
    public void An_account_s_latest_record_is_the_one_with_the_latest_date()
    {
        Assert.Equal(Record(3, 900m, 100m), AccountRecord.Latest([Record(1, 700m, 0m), Record(3, 900m, 100m), Record(2, 800m, 0m)]));
        Assert.Null(AccountRecord.Latest([]));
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

    private static AccountRecord Record(int month, decimal valueBefore, decimal contribution) => new(new DateOnly(2026, month, 1), valueBefore, contribution);
}
