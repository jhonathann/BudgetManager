using BudgetManager.Domain.Wealth;

namespace BudgetManager.Domain.Accounts;

/// <summary>
/// One record of an account on a date (D35), at most one a day: its value before that day's contribution, and the
/// contribution (+ put in, − taken out; 0 when the record only notes the value). The value after is calculated
/// (<see cref="AccountRecord.ValueAfter"/>). For a debt, the value is what is owed.
/// </summary>
public class AccountEntry
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid AccountId { get; set; }

    public DateOnly RecordedOn { get; set; }

    public decimal ValueBefore { get; set; }

    public decimal Contribution { get; set; }

    public Guid CreatedBy { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>What the rules read from it (<see cref="Returns"/>, <see cref="NetWorth"/>, <see cref="AccountRules"/>).</summary>
    public AccountRecord Record => new(RecordedOn, ValueBefore, Contribution);
}
