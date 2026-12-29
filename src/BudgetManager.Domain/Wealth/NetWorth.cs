using BudgetManager.Domain.Accounts;

namespace BudgetManager.Domain.Wealth;

/// <summary>
/// What the family has minus what it owes (D35), from each account's latest value. Calculated, never stored.
/// </summary>
public static class NetWorth
{
    /// <summary>Whether an account's value is owed, so counts against net worth: a card's balance (and a debt's, #178).</summary>
    public static bool IsOwed(AccountKind kind) => kind is AccountKind.CreditCard;

    /// <summary>Σ the latest value of every account − Σ what is owed.</summary>
    public static decimal Of(IEnumerable<(AccountKind Kind, decimal Value)> accounts) =>
        accounts.Sum(a => IsOwed(a.Kind) ? -a.Value : a.Value); // a null list: ArgumentNullException, from Sum
}
