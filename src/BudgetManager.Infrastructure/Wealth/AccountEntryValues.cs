namespace BudgetManager.Infrastructure.Wealth;

/// <summary>A record's values, as sent: its date, the value before that day's contribution, and the contribution.</summary>
public sealed record AccountEntryValues(DateOnly RecordedOn, decimal ValueBefore, decimal Contribution);

/// <summary>One account's values in a day's records (<see cref="AccountEntries.SaveDayAsync"/>).</summary>
public sealed record AccountDayValue(Guid AccountId, decimal ValueBefore, decimal Contribution);
