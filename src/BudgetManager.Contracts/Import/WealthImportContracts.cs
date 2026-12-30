using System.Text.Json.Serialization;
using BudgetManager.Domain.Accounts;

namespace BudgetManager.Contracts.Import;

/// <summary>
/// The wealth history to import (#182, D35): the accounts and their records, written to a file by the local reader
/// (BudgetManager.Import) for the admin tool to carry out, as <see cref="ImportRequest"/> is for the budget. It holds
/// real names and amounts, so the file stays out of the repository (D12); its fields may be missing in a file, but a
/// misspelled one is refused (an owner or an institution may be null, so it would pass for none).
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record WealthImportRequest(IReadOnlyList<ImportAccountRequest>? Accounts);

/// <summary>An account's settings, its owner by their member name in the app (null: the family), and its records, oldest first.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ImportAccountRequest(
    string? Name, AccountKind? Kind, string? Institution, string? Owner, bool? FollowsReturn, IReadOnlyList<ImportAccountRecordRequest>? Records);

/// <summary>An account's record on a day: its value before that day's contribution, and the contribution (+ put in, − taken out).</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ImportAccountRecordRequest(DateOnly? RecordedOn, decimal? ValueBefore, decimal? Contribution);
