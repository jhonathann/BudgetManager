using BudgetManager.Domain.Accounts;

namespace BudgetManager.Domain.Wealth;

/// <summary>What an account is, as «Patrimonio» lists it (D35): money available, savings and funds, investments, pensions, assets and debts.</summary>
public enum AccountGroup
{
    Available,
    Savings,
    Investments,
    Pensions,
    Assets,
    Debts,
}

/// <summary>Which group each kind of account is listed in (D35), and the groups' order on screen.</summary>
public static class AccountGroups
{
    /// <summary>The groups in the order «Patrimonio» lists them.</summary>
    public static IReadOnlyList<AccountGroup> Ordered { get; } = Enum.GetValues<AccountGroup>();

    public static AccountGroup Of(AccountKind kind) => kind switch
    {
        AccountKind.Bank or AccountKind.Cash => AccountGroup.Available,
        AccountKind.Savings => AccountGroup.Savings,
        AccountKind.Investment => AccountGroup.Investments,
        AccountKind.Pension => AccountGroup.Pensions,
        AccountKind.Asset => AccountGroup.Assets,
        AccountKind.CreditCard or AccountKind.Debt => AccountGroup.Debts,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a kind of account."),
    };
}
