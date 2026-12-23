using BudgetManager.Domain.Budgeting;

namespace BudgetManager.Ui.Budgeting;

/// <summary>
/// An income entry's values in <see cref="IncomeEntryDialog"/>: who earned it (null: the household), kind, date,
/// amount (null only to start a new entry with it empty) and note.
/// </summary>
public sealed record IncomeEntryValues(Guid? MemberId, IncomeKind Kind, DateOnly ReceivedOn, decimal? Amount, string? Description);

/// <summary>Someone who can be named as the earner: their id (null: the household), how they read, and their colour.</summary>
public sealed record Earner(Guid? Id, string Label, string Color);
