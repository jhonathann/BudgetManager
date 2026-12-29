namespace BudgetManager.Domain.Wealth;

/// <summary>
/// One account's record on a date (D35): its value before that date's contribution, and the contribution (+ put in,
/// − taken out; 0 when the record only notes the value).
/// </summary>
public readonly record struct AccountRecord(DateOnly On, decimal ValueBefore, decimal Contribution)
{
    /// <summary>The value once the contribution is in (or the withdrawal out).</summary>
    public decimal ValueAfter => ValueBefore + Contribution;

    /// <summary>An account's latest record by date (its current value); null with none.</summary>
    public static AccountRecord? Latest(IEnumerable<AccountRecord> records) =>
        records.Select(r => (AccountRecord?)r).MaxBy(r => r!.Value.On);

    /// <summary>An account's latest record on or before <paramref name="day"/> (its value that day); null with none by then.</summary>
    public static AccountRecord? LatestBy(IEnumerable<AccountRecord> records, DateOnly day) => Latest(records.Where(r => r.On <= day));
}
