using BudgetManager.Contracts.Wealth;
using BudgetManager.Domain.Accounts;
using BudgetManager.Domain.Wealth;
using BudgetManager.Ui.Shell;

namespace BudgetManager.Ui.Wealth;

/// <summary>How accounts read on screen, in Spanish (D28). A new kind fails loudly here.</summary>
public static class AccountLabels
{
    /// <summary>The owner of an account no member owns.</summary>
    public const string Family = "Familia";

    /// <summary>A name that isn't known: a member's (the names didn't load), or an account's added since.</summary>
    public const string Unknown = "—";

    /// <summary>The kinds in the order the account form offers them: «Patrimonio»'s classes' order (<see cref="AccountClasses"/>).</summary>
    public static readonly IReadOnlyList<AccountKind> Offered =
        [.. AccountClasses.Ordered.SelectMany(c => Enum.GetValues<AccountKind>().Where(k => AccountClasses.Of(k) == c))];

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

    /// <summary>Who an account is: a member by name (from <paramref name="names"/>, by id), or the family.</summary>
    public static string Owner(Guid? owner, IReadOnlyDictionary<Guid, string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        return owner is { } member ? names.GetValueOrDefault(member, Unknown) : Family;
    }

    /// <summary>What an account's value is called: what is owed, for a debt or a card (<see cref="NetWorth.IsOwed"/>), else its value.</summary>
    public static string ValueLabel(bool owed) => owed ? "Lo que se debe" : "Valor";

    /// <summary>What a followed account put in and gained: «Aportado $ 1.500.000 · Ganancia + $ 150.000 (+10,0 %)».</summary>
    public static string PutInAndGain(ReturnsResponse returns)
    {
        ArgumentNullException.ThrowIfNull(returns);
        return $"Aportado {Formats.Money(returns.PutIn)} · Ganancia {Gain(returns)}";
    }

    /// <summary>A gain with its sign, and its share of what was put in when there is one: «+ $ 150.000 (+12,4 %)».</summary>
    public static string Gain(ReturnsResponse returns)
    {
        ArgumentNullException.ThrowIfNull(returns);
        return Formats.SignedMoney(returns.Gain) + (returns.GainShare is { } share ? $" ({Formats.SignedRate(share)})" : "");
    }

    /// <summary>What an account is, under its name: its kind, and its institution when it has one.</summary>
    public static string Detail(AccountResponse account)
    {
        ArgumentNullException.ThrowIfNull(account);
        return account.Institution is { } institution ? $"{Kind(account.Kind)} · {institution}" : Kind(account.Kind);
    }
}
