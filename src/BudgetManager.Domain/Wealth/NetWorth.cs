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
        accounts.Sum(a => Counted(a.Kind, AccountRecord.Latest(a.Records))); // a null list: ArgumentNullException, from Sum

    /// <summary>
    /// Net worth at the end of each month (each account's latest record on or before that day), from the month of the
    /// first record of any account to <paramref name="through"/>'s; none without records (#179, «Resumen»'s chart).
    /// </summary>
    public static IReadOnlyList<(DateOnly Month, decimal NetWorth)> ByMonth(
        IEnumerable<(AccountKind Kind, IEnumerable<AccountRecord> Records)> accounts, DateOnly through)
    {
        var histories = accounts.Select(a => (a.Kind, Records: a.Records.ToList())).ToList();
        if (histories.SelectMany(h => h.Records).Select(r => (DateOnly?)r.On).Min() is not { } first)
        {
            return [];
        }

        var months = new List<(DateOnly, decimal)>();
        for (var month = new DateOnly(first.Year, first.Month, 1); month <= through; month = month.AddMonths(1))
        {
            var end = month.AddMonths(1).AddDays(-1);
            months.Add((month, histories.Sum(h => Counted(h.Kind, AccountRecord.LatestBy(h.Records, end)))));
        }

        return months;
    }

    /// <summary>What a record adds to net worth: its value after, against it when owed; nothing without one.</summary>
    private static decimal Counted(AccountKind kind, AccountRecord? record) =>
        record is { } r ? (IsOwed(kind) ? -r.ValueAfter : r.ValueAfter) : 0m;
}
