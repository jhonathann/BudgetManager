using System.Data;
using BudgetManager.Contracts.Budgeting;
using BudgetManager.Contracts.Wealth;
using BudgetManager.Domain.Accounts;
using BudgetManager.Domain.Refusals;
using BudgetManager.Domain.Wealth;
using BudgetManager.Infrastructure.Movements;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BudgetManager.Infrastructure.Wealth;

/// <summary>
/// «Patrimonio»'s reads (D35, #178), calculated from the stored records on every read (data-model principle 2), in one
/// snapshot: every account with its latest value, what the followed accounts earned (<see cref="Returns"/>, pooled
/// for a group, <see cref="Institutions"/>, and for all of them) and net worth (<see cref="NetWorth"/>); and one
/// account with its records. Archived accounts count too: what they held and earned is still the family's history.
/// </summary>
public sealed class WealthOverview(BudgetDbContext db, TimeProvider time)
{
    public async Task<WealthResponse> ReadAsync(CancellationToken cancellationToken)
    {
        await using var snapshot = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        var accounts = await db.Accounts.AsNoTracking().OrderBy(a => a.Name).ThenBy(a => a.Id).ToListAsync(cancellationToken);
        var entries = await db.AccountEntries.AsNoTracking().ToListAsync(cancellationToken); // a record a month per account: a few thousand rows at most
        var records = entries.ToLookup(e => e.AccountId, e => e.Record);

        var thisMonth = Months.Of(Dates.FamilyToday(time));
        var followed = accounts.Where(a => a.FollowsReturn).ToList();
        var groups = Institutions.Grouped(followed, a => a.Institution)
            .Select(g => new GroupReturnsResponse(g.Key, [.. g.Select(a => a.Id)], WealthResponses.Figures([.. g.Select(a => records[a.Id])])))
            .ToList();
        return new WealthResponse(
            NetWorth.Of(accounts.Select(a => (a.Kind, records[a.Id]))),
            [.. accounts.Select(a => WealthResponses.Listed(a, records[a.Id], thisMonth))],
            WealthResponses.Figures([.. followed.Select(a => records[a.Id])]),
            groups,
            [.. NetWorth.ByMonth(accounts.Select(a => (a.Kind, records[a.Id])), thisMonth).Select(m => new NetWorthMonthResponse(m.Month, m.NetWorth))],
            WealthResponses.Months(Returns.ByMonth(followed.Select(a => records[a.Id]), thisMonth)));
    }

    /// <summary>
    /// What was logged in the month starting <paramref name="month"/> in the rubros feeding each account (#181), archived
    /// rubros' movements too: each account once, the movements of its rubros added up.
    /// </summary>
    public async Task<IReadOnlyList<LoggedContributionResponse>> LoggedContributionsAsync(DateOnly month, CancellationToken cancellationToken) =>
        [.. (await db.Movements.AsNoTracking().OccurredIn(month)
                .Join(db.Rubros.Where(r => r.FedAccountId != null), m => m.RubroId, r => r.Id, (m, r) => new { AccountId = r.FedAccountId, m.Amount })
                .GroupBy(x => x.AccountId)
                .Select(g => new { AccountId = g.Key!.Value, Amount = g.Sum(x => x.Amount) })
                .OrderBy(g => g.AccountId)
                .ToListAsync(cancellationToken))
            .Select(g => new LoggedContributionResponse(g.AccountId, g.Amount))];

    /// <summary>Every account's record on <paramref name="day"/> (#181), by account.</summary>
    public async Task<IReadOnlyList<AccountDayRecordResponse>> DayAsync(DateOnly day, CancellationToken cancellationToken) =>
        await db.AccountEntries.AsNoTracking().Where(e => e.RecordedOn == day).OrderBy(e => e.AccountId)
            .Select(e => new AccountDayRecordResponse(e.AccountId, e.ValueBefore, e.Contribution)).ToListAsync(cancellationToken);

    public async Task<AccountDetailResponse> AccountAsync(Guid accountId, CancellationToken cancellationToken)
    {
        await using var snapshot = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        var account = await db.Accounts.AsNoTracking().SingleOrDefaultAsync(a => a.Id == accountId, cancellationToken)
            ?? throw new NotFoundException("No such account.");
        var entries = await db.AccountEntries.AsNoTracking()
            .Where(e => e.AccountId == accountId)
            .OrderBy(e => e.RecordedOn)
            .ToListAsync(cancellationToken);
        var records = entries.Select(e => e.Record).ToList();
        var thisMonth = Months.Of(Dates.FamilyToday(time));

        // What it had earned by each record and its change there, only for a followed account: in date order, as the entries are.
        var byRecord = account.FollowsReturn ? Returns.ByRecord(records) : null;
        return new AccountDetailResponse(
            WealthResponses.Listed(account, records, thisMonth),
            [.. entries.Select((e, i) => WealthResponses.EntryFigures(e, byRecord?[i]))],
            WealthResponses.Months(Returns.ByMonth([records], thisMonth)));
    }
}
