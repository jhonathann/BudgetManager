using BudgetManager.Domain.Accounts;

namespace BudgetManager.Domain.Wealth;

/// <summary>
/// What the family has minus what it owes (D35), from each account's latest record. Calculated, never stored.
/// </summary>
public static class NetWorth
{
    /// <summary>Whether an account's value is owed, so counts against net worth: a card's balance and a debt's.</summary>
    public static bool IsOwed(AccountKind kind) => kind is AccountKind.CreditCard or AccountKind.Debt;

    /// <summary>
    /// Σ every account's value − Σ what is owed, each from its latest record by date, after that day's contribution (as
    /// <see cref="Returns"/> counts it); an account with no record yet counts nothing.
    /// </summary>
    public static decimal Of(IEnumerable<(AccountKind Kind, IEnumerable<AccountRecord> Records)> accounts) =>
        accounts.Sum(a => Latest(a.Records) is { } latest ? (IsOwed(a.Kind) ? -latest.ValueAfter : latest.ValueAfter) : 0m); // a null list: ArgumentNullException, from Sum

    /// <summary>An account's latest record by date; null with none.</summary>
    public static AccountRecord? Latest(IEnumerable<AccountRecord> records) =>
        records.Select(r => (AccountRecord?)r).MaxBy(r => r!.Value.On);
}
