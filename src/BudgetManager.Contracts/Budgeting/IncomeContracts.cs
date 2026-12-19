using BudgetManager.Domain.Budgeting;

namespace BudgetManager.Contracts.Budgeting;

/// <summary>
/// A month's income (D14: an entry funds the month it's received in): its entries in the order received, and their
/// total. <see cref="Month"/> is "yyyy-MM".
/// </summary>
public sealed record IncomeMonthResponse(string Month, decimal Total, IReadOnlyList<IncomeEntryResponse> Entries);

/// <summary>A payment received. <see cref="MemberId"/> is who earned it, or null for the household's.</summary>
public sealed record IncomeEntryResponse(
    Guid Id, Guid? MemberId, IncomeKind Kind, DateOnly ReceivedOn, decimal Amount, string? Description, Guid CreatedBy, DateTimeOffset CreatedAt);

/// <summary>A new income entry, or an entry's new values (all of them: an edit replaces the entry's fields).</summary>
public sealed record IncomeEntryRequest(Guid? MemberId, IncomeKind? Kind, DateOnly? ReceivedOn, decimal? Amount, string? Description);
