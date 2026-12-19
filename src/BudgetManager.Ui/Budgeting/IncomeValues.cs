using BudgetManager.Domain.Budgeting;

namespace BudgetManager.Ui.Budgeting;

/// <summary>What <see cref="IncomeEntryDialog"/> sends: who earned it (null: the household), kind, date, amount, note.</summary>
public sealed record IncomeValues(Guid? MemberId, IncomeKind Kind, DateOnly ReceivedOn, decimal Amount, string? Description);

/// <summary>Someone who can be named as the earner: their id (null: the household) and how they read.</summary>
public sealed record Earner(Guid? Id, string Label);
