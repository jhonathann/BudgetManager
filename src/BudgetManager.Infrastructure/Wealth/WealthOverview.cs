using System.Data;
using BudgetManager.Contracts.Budgeting;
using BudgetManager.Contracts.Wealth;
using BudgetManager.Domain.Accounts;
using BudgetManager.Domain.Refusals;
using BudgetManager.Domain.Wealth;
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
            [.. Returns.ByMonth(followed.Select(a => records[a.Id]), thisMonth).Select(m => new InvestedMonthResponse(m.Month, m.PutIn, m.Value))]);
    }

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
        var toDate = Returns.ToDate(records); // by date, as the entries are
        return new AccountDetailResponse(
            WealthResponses.Listed(account, records, thisMonth),
            [.. entries.Select((e, i) => account.FollowsReturn
                ? new AccountEntryFiguresResponse(WealthResponses.Entry(e), toDate[i].ToDate.Gain, toDate[i].ToDate.Xirr)
                : new AccountEntryFiguresResponse(WealthResponses.Entry(e), null, null))],
            [.. Returns.ByMonth([records], thisMonth).Select(m => new InvestedMonthResponse(m.Month, m.PutIn, m.Value))]);
    }
}
