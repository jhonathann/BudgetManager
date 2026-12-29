using BudgetManager.Domain.Accounts;

namespace BudgetManager.Domain.Wealth;

/// <summary>
/// What an account is, as «Patrimonio» lists it (D35's "grouped by what it is"): money available, savings and funds,
/// investments, pensions, assets and debts. Not to be mixed up with a group, an institution's accounts (D35).
/// </summary>
public enum AccountClass
{
    Available,
    Savings,
    Investments,
    Pensions,
    Assets,
    Debts,
}

/// <summary>Which class each kind of account is listed in (D35), and the classes' order on screen.</summary>
public static class AccountClasses
{
    /// <summary>The classes in the order «Patrimonio» lists them.</summary>
    public static IReadOnlyList<AccountClass> Ordered { get; } = Enum.GetValues<AccountClass>();

    public static AccountClass Of(AccountKind kind) => kind switch
    {
        AccountKind.Bank or AccountKind.Cash => AccountClass.Available,
        AccountKind.Savings => AccountClass.Savings,
        AccountKind.Investment => AccountClass.Investments,
        AccountKind.Pension => AccountClass.Pensions,
        AccountKind.Asset => AccountClass.Assets,
        AccountKind.CreditCard or AccountKind.Debt => AccountClass.Debts,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a kind of account."),
    };
}
