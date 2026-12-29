using BudgetManager.Domain.Accounts;

namespace BudgetManager.Domain.Wealth;

/// <summary>
/// What the family has minus what it owes (D35), from each account's latest value. Calculated, never stored.
/// </summary>
public static class NetWorth
{
    /// <summary>Whether an account's value is owed, so counts against net worth: a card's balance and a debt's.</summary>
    public static bool IsOwed(AccountKind kind) => kind is AccountKind.CreditCard or AccountKind.Debt;

    /// <summary>
    /// Σ every account's value − Σ what is owed, each from its latest record, after that day's contribution (as
    /// <see cref="Returns"/> counts it).
    /// </summary>
    public static decimal Of(IEnumerable<(AccountKind Kind, AccountRecord Latest)> accounts) =>
        accounts.Sum(a => IsOwed(a.Kind) ? -a.Latest.ValueAfter : a.Latest.ValueAfter); // a null list: ArgumentNullException, from Sum
}
