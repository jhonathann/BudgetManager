using BudgetManager.Domain.Budgeting;

namespace BudgetManager.Contracts.Budgeting;

/// <summary>
/// A month's income (D14: an entry funds the month it's received in): its entries in the order received, and their
/// total. <see cref="Month"/> is the month's first day (<see cref="Months"/>).
/// </summary>
public sealed record IncomeMonthResponse(DateOnly Month, decimal Total, IReadOnlyList<IncomeEntryResponse> Entries);

/// <summary>A payment received. <see cref="MemberId"/> is who earned it, or null for the household's.</summary>
public sealed record IncomeEntryResponse(
    Guid Id, Guid? MemberId, IncomeKind Kind, DateOnly ReceivedOn, decimal Amount, string? Description, Guid CreatedBy, DateTimeOffset CreatedAt);

/// <summary>
/// A new income entry, or an entry's new values (all of them: an edit replaces the entry's fields). A new entry
/// carries its <see cref="Id"/>, a UUID v7 the app makes when the form opens (data-model.md, principle 2): sending
/// it again (a retry after no answer) saves nothing new. An edit takes its id from the address instead.
/// </summary>
public sealed record IncomeEntryRequest(Guid? Id, Guid? MemberId, IncomeKind? Kind, DateOnly? ReceivedOn, decimal? Amount, string? Description);
