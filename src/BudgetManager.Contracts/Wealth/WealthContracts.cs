using BudgetManager.Domain.Accounts;

namespace BudgetManager.Contracts.Wealth;

/// <summary>
/// «Patrimonio» (D35, #178): <see cref="NetWorth"/> (every account's latest value, after that day's contribution, what
/// is owed counting against it), every account, archived ones too, by name, and what the accounts whose return is
/// followed earned: all of them together (<see cref="Followed"/>) and by group (<see cref="FollowedGroups"/>, by
/// institution, the accounts without one last). Calculated on every read.
/// </summary>
public sealed record WealthResponse(
    decimal NetWorth, IReadOnlyList<AccountResponse> Accounts, ReturnsResponse Followed, IReadOnlyList<GroupReturnsResponse> FollowedGroups);

/// <summary>
/// An account and its latest record: <see cref="LatestOn"/> (null with no record yet) and <see cref="Value"/> (after
/// that day's contribution; 0 with no record; for a debt or a card, what is owed). <see cref="Returns"/> only when its
/// return is followed. <see cref="OwnerMemberId"/> is null when the account is the family's.
/// </summary>
public sealed record AccountResponse(
    Guid Id, string Name, AccountKind Kind, string? Institution, Guid? OwnerMemberId, bool FollowsReturn,
    decimal? FixedMonthlyContribution, bool Archived, DateOnly? LatestOn, decimal Value, ReturnsResponse? Returns);

/// <summary>
/// What was put in (net of what was taken out, an opening value counting as put in that day), the latest value, the
/// gain, the gain as a share of what was put in (0.124 = 12.4%; null when nothing is left put in), the XIRR since the
/// start and over the last 6 months (0.089 = 8.9% a year; null when it isn't shown, D35). For several accounts, their
/// flows pooled.
/// </summary>
public sealed record ReturnsResponse(decimal PutIn, decimal Value, decimal Gain, decimal? GainShare, decimal? Xirr, decimal? RecentXirr);

/// <summary>A group's followed accounts together: those with this institution (null: the ones without one).</summary>
public sealed record GroupReturnsResponse(string? Institution, ReturnsResponse Returns);

/// <summary>An account's own page: the account and every record, oldest first.</summary>
public sealed record AccountDetailResponse(AccountResponse Account, IReadOnlyList<AccountRecordResponse> Records);

/// <summary>
/// A record: its date, the value before that day's contribution, the contribution (+ put in, − taken out, 0 when it
/// only notes the value), the value after (calculated), and who noted it.
/// </summary>
public sealed record AccountRecordResponse(Guid Id, DateOnly On, decimal ValueBefore, decimal Contribution, decimal ValueAfter, Guid CreatedBy);
