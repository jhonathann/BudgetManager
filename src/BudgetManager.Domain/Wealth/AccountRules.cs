using BudgetManager.Domain.Accounts;

namespace BudgetManager.Domain.Wealth;

/// <summary>What an account's settings may be (D35, #178, the user's choices).</summary>
public static class AccountRules
{
    /// <summary>
    /// Whether an account of this kind is something the family has, so may have its return followed or a fixed monthly
    /// contribution: a debt's or a card's value is owed (it would count as money invested, and its payment isn't savings).
    /// </summary>
    public static bool IsHeld(AccountKind kind) => !NetWorth.IsOwed(kind);

    /// <summary>
    /// Whether an account may be archived: only once its latest value is 0, or with no record. An archived account leaves
    /// «Actualizar saldos», so a value left in it would stay in net worth for good.
    /// </summary>
    public static bool CanArchive(IEnumerable<AccountRecord> records) => AccountRecord.Latest(records) is not { } latest || latest.ValueAfter == 0m;
}
