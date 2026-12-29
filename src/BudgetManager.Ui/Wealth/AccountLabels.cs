using BudgetManager.Domain.Accounts;

namespace BudgetManager.Ui.Wealth;

/// <summary>How accounts read on screen, in Spanish (D28). A new kind fails loudly here.</summary>
public static class AccountLabels
{
    /// <summary>The owner of an account no member owns.</summary>
    public const string Family = "Familia";

    /// <summary>The kinds in the order the account form offers them: what the family has, then what it owes.</summary>
    public static readonly IReadOnlyList<AccountKind> Offered =
    [
        AccountKind.Bank, AccountKind.Cash, AccountKind.Savings, AccountKind.Investment, AccountKind.Pension, AccountKind.Asset,
        AccountKind.CreditCard, AccountKind.Debt,
    ];

    public static string Kind(AccountKind kind) => kind switch
    {
        AccountKind.Bank => "Cuenta bancaria",
        AccountKind.CreditCard => "Tarjeta de crédito",
        AccountKind.Cash => "Efectivo",
        AccountKind.Investment => "Inversión",
        AccountKind.Pension => "Pensión",
        AccountKind.Savings => "Ahorro o fondo",
        AccountKind.Asset => "Bien",
        AccountKind.Debt => "Deuda",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, $"No Spanish label for {nameof(AccountKind)}.{kind}."),
    };
}
