namespace BudgetManager.Ui.Movements;

/// <summary>
/// A movement's values in <see cref="MovementDialog"/>: its rubro, the day it happened, the amount (+ purchase,
/// − refund) and the optional merchant and note. The rubro and amount are null only to start a new movement empty.
/// </summary>
public sealed record MovementValues(Guid? RubroId, DateOnly OccurredOn, decimal? Amount, string? Merchant, string? Note);
