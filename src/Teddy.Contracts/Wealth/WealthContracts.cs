using Teddy.Domain.Accounts;

namespace Teddy.Contracts.Wealth;

/// <summary>
/// «Patrimonio» (D35, #178): <see cref="NetWorth"/> (every account's latest value, after that day's contribution, what
/// is owed counting against it), every account, archived ones too, by name, and what the accounts whose return is
/// followed earned: all of them together (<see cref="Followed"/>) and by group (<see cref="FollowedGroups"/>, by
/// institution, the accounts without one last: <c>Institutions</c>). <see cref="Months"/> is net worth at each month's
/// end, from the month of the first record to this month (the family's date), for «Resumen»'s chart (#179);
/// <see cref="FollowedMonths"/>, what the followed accounts had put in and were worth together at each month's end, from
/// the month of their first record, for «Inversiones»' chart (#180). Calculated on every read.
/// </summary>
public sealed record WealthResponse(
    decimal NetWorth, IReadOnlyList<AccountResponse> Accounts, ReturnsResponse Followed, IReadOnlyList<GroupReturnsResponse> FollowedGroups,
    IReadOnlyList<NetWorthMonthResponse> Months, IReadOnlyList<InvestedMonthResponse> FollowedMonths);

/// <summary>A month (its first day) and net worth at its end, each account's latest record on or before then counting.</summary>
public sealed record NetWorthMonthResponse(DateOnly Month, decimal NetWorth);

/// <summary>A month (its first day), what was put in by then and the value at its end, each account's records on or before then counting.</summary>
public sealed record InvestedMonthResponse(DateOnly Month, decimal PutIn, decimal Value);

/// <summary>
/// An account and its latest record: <see cref="LatestOn"/> (null with no record yet) and <see cref="Value"/> (after
/// that day's contribution; 0 with no record; for a debt or a card, what is owed). <see cref="Returns"/> only when its
/// return is followed. <see cref="OwnerMemberId"/> is null when the account is the family's. <see cref="ValueAtMonthStart"/>
/// is its value at the end of last month (the family's date), null with no record before this month, for «Resumen»'s
/// change this month (#179).
/// </summary>
public sealed record AccountResponse(
    Guid Id, string Name, AccountKind Kind, string? Institution, Guid? OwnerMemberId, bool FollowsReturn,
    decimal? FixedMonthlyContribution, bool Archived, DateOnly? LatestOn, decimal Value, ReturnsResponse? Returns,
    decimal? ValueAtMonthStart);

/// <summary>
/// What was put in (net of what was taken out, an opening value counting as put in that day), the latest value, the
/// gain, the gain as a share of what was put in (0.124 = 12.4%; null when nothing is left put in), the XIRR since the
/// start, over the last 6 months and over the last 12 (0.089 = 8.9% a year; null when it isn't shown, D35). For several
/// accounts, their flows pooled. And the volatility, how much they go up and down in a year, since the start and over the
/// last 12 months (0.059 = 5.9%; null without a year of money in them, with too few changes, or too large to mean anything, #227).
/// </summary>
public sealed record ReturnsResponse(
    decimal PutIn, decimal Value, decimal Gain, decimal? GainShare, decimal? Xirr, decimal? RecentXirr, decimal? TwelveMonthsXirr,
    decimal? Volatility, decimal? TwelveMonthsVolatility);

/// <summary>
/// A group's followed accounts together: those with this institution, however it is capitalized, named as its first
/// account writes it (null: the ones without one), and their ids in the accounts' order, for the screens to nest them.
/// </summary>
public sealed record GroupReturnsResponse(string? Institution, IReadOnlyList<Guid> AccountIds, ReturnsResponse Returns);

/// <summary>
/// An account's own page: the account, every record (stored as an entry) oldest first with what the account had earned
/// by then and its change since the one before, and its value and what was put in at each month's end, from its first record's month to this month (the
/// family's date), for its chart (#180). What was put in means something only when the account's return is followed.
/// </summary>
public sealed record AccountDetailResponse(
    AccountResponse Account, IReadOnlyList<AccountEntryFiguresResponse> Entries, IReadOnlyList<InvestedMonthResponse> Months);

/// <summary>
/// An account's record on a day (#181): «Actualizar saldos» starts that day's rows from them, saying a save replaces
/// them, so a contribution noted that day isn't lost.
/// </summary>
public sealed record AccountDayRecordResponse(Guid AccountId, decimal ValueBefore, decimal Contribution);

/// <summary>
/// What was logged in a month in the savings rubros that feed an account (D35, #181), net of refunds: offered as its
/// contribution in «Actualizar saldos», never saved by itself. Only accounts with such movements that month.
/// </summary>
public sealed record LoggedContributionResponse(Guid AccountId, decimal Amount);

/// <summary>
/// A record with the account's gain and XIRR from its first record to this one (#180); none for an account whose return
/// isn't followed. The XIRR is null too until the money has been in 30 days, or with no single rate to find (D35).
/// <see cref="Change"/> is what it gained or lost since the record before, without this one's contribution, and
/// <see cref="ChangeShare"/> that as a share of the value the record before left (0.012 = 1.2%): both null for the first
/// record, the share also when the one before left nothing (#204).
/// </summary>
public sealed record AccountEntryFiguresResponse(
    AccountEntryResponse Entry, decimal? Gain, decimal? Xirr, decimal? Change, decimal? ChangeShare);

/// <summary>
/// A record (an account's entry on a date): the value before that day's contribution, the contribution (+ put in,
/// − taken out, 0 when it only notes the value), the value after (calculated), and who noted it and when.
/// </summary>
public sealed record AccountEntryResponse(
    Guid Id, DateOnly RecordedOn, decimal ValueBefore, decimal Contribution, decimal ValueAfter, Guid CreatedBy, DateTimeOffset CreatedAt);

/// <summary>
/// A new account, or an account's new settings (admins only; every field is sent, so a missing institution clears it).
/// <see cref="Institution"/> is its group; <see cref="OwnerMemberId"/> an active member, or null for the family's.
/// Only an account the family has (not a debt or a card) can have its return followed or a fixed monthly contribution
/// (more than 0, or null for none). Names are unique among the active accounts of one institution, capitals ignored.
/// </summary>
public sealed record AccountRequest(
    string? Name, AccountKind? Kind, string? Institution = null, Guid? OwnerMemberId = null, bool FollowsReturn = false,
    decimal? FixedMonthlyContribution = null);

/// <summary>
/// A new record for an account (any member), under the id the app made for it (a UUID v7), so a retry saves nothing
/// new: the date (2000 to today), the value before that day's contribution (0 or more; for a debt or a card, what is
/// owed) and the contribution (+ put in, − taken out; 0, the default, when it only notes the value; only for an
/// account whose return is followed). An account has at most one record a day; only active accounts take records.
/// </summary>
public sealed record AccountEntryRequest(Guid? Id, Guid? AccountId, DateOnly? RecordedOn, decimal? ValueBefore, decimal? Contribution = 0m);

/// <summary>A record's new date and values (its account stays), with the same rules as a new one.</summary>
public sealed record EditAccountEntryRequest(DateOnly? RecordedOn, decimal? ValueBefore, decimal? Contribution = 0m);

/// <summary>
/// «Actualizar saldos»: several accounts' values on one date, saved all at once or not at all. Each account's record
/// that day is added, or replaced if it has one; each account once.
/// </summary>
public sealed record AccountDayRequest(DateOnly? RecordedOn, IReadOnlyList<AccountDayValueRequest>? Accounts);

/// <summary>One account's value on the day's date, and its contribution (0, the default, when it only notes the value).</summary>
public sealed record AccountDayValueRequest(Guid? AccountId, decimal? ValueBefore, decimal? Contribution = 0m);
