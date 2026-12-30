namespace BudgetManager.Contracts.Wealth;

/// <summary>
/// «Calcular» (D35, #183; any member): splits <see cref="Amount"/> (1 or more; its cents aren't split) between the accounts
/// that share the month in the address, by their returns now, and keeps it, under the id the app made for it (a UUID
/// v7), so a retry saves nothing new.
/// </summary>
public sealed record SplitCalculationRequest(Guid? Id, decimal? Amount);

/// <summary>
/// A month's savings split as it was calculated: who and when, and what each account got, in whole pesos that add up to
/// what was split. Balances noted later don't change it.
/// </summary>
public sealed record SplitCalculationResponse(Guid Id, Guid CalculatedBy, DateTimeOffset CalculatedAt, IReadOnlyList<SplitPartResponse> Parts);

/// <summary>
/// An account's part, and the day it was noted: the account's first contribution of the month, even from before the
/// calculation (null: none yet, so its part is still to be used).
/// </summary>
public sealed record SplitPartResponse(Guid AccountId, decimal Amount, DateOnly? NotedOn);
