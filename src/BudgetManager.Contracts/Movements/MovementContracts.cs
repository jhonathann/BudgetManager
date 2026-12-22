using BudgetManager.Contracts.Budgeting;
using BudgetManager.Domain.Movements;

namespace BudgetManager.Contracts.Movements;

/// <summary>
/// A month's movements (D17, #24), in the order they happened (a day's in the order they were logged), and their total
/// (what was spent, net of refunds). <see cref="Month"/> is the month's first day (<see cref="Months"/>). Each names
/// its rubro by id; the screens read the names from the category tree. <see cref="RecentRubros"/> are the last rubros
/// the member asking logged movements in, in any month, the most recent first (#91: the form's «Recientes»).
/// </summary>
public sealed record MovementMonthResponse(DateOnly Month, decimal Total, IReadOnlyList<MovementResponse> Movements, IReadOnlyList<Guid> RecentRubros);

/// <summary>A purchase (positive amount) or refund (negative), in a rubro. <see cref="UpdatedAt"/> is null until it is first edited.</summary>
public sealed record MovementResponse(
    Guid Id, Guid RubroId, DateOnly OccurredOn, decimal Amount, string? Merchant, string? Note, MovementSource Source,
    Guid CreatedBy, DateTimeOffset CreatedAt, DateTimeOffset? UpdatedAt);

/// <summary>
/// A new movement, or a movement's new values (all of them: an edit replaces its fields). A new one carries its
/// <see cref="Id"/>, a UUID v7 the app makes when the form opens (data-model.md, principle 2; ready for the offline
/// outbox, D6): sending it again (a retry after no answer) saves nothing new. An edit takes its id from the address.
/// </summary>
public sealed record MovementRequest(Guid? Id, Guid? RubroId, DateOnly? OccurredOn, decimal? Amount, string? Merchant, string? Note);
