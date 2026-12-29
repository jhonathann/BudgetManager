using System.Data;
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
/// for a group and for all of them) and net worth (<see cref="NetWorth"/>); and one account with its records.
/// Archived accounts count too: what they held and earned is still the family's history.
/// </summary>
public sealed class WealthOverview(BudgetDbContext db)
{
    /// <summary>Accounts in the same institution, however it is capitalized, are one group.</summary>
    private static readonly StringComparer Groups = StringComparer.InvariantCultureIgnoreCase;

    public async Task<WealthResponse> ReadAsync(CancellationToken cancellationToken)
    {
        await using var snapshot = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        var accounts = await db.Accounts.AsNoTracking().OrderBy(a => a.Name).ThenBy(a => a.Id).ToListAsync(cancellationToken);
        var entries = await db.AccountEntries.AsNoTracking()
            .Select(e => new { e.AccountId, e.RecordedOn, e.ValueBefore, e.Contribution })
            .ToListAsync(cancellationToken); // a record a month per account: a few thousand rows at most
        var records = entries.ToLookup(e => e.AccountId, e => new AccountRecord(e.RecordedOn, e.ValueBefore, e.Contribution));

        var netWorth = NetWorth.Of(accounts.Where(a => records[a.Id].Any()).Select(a => (a.Kind, Latest(records[a.Id]))));
        var followed = accounts.Where(a => a.FollowsReturn).ToList();
        var groups = followed.GroupBy(a => a.Institution, Groups)
            .OrderBy(g => g.Key is null)
            .ThenBy(g => g.Key, Groups)
            .Select(g => new GroupReturnsResponse(g.Key, Figures([.. g.Select(a => records[a.Id])])))
            .ToList();
        return new WealthResponse(
            netWorth,
            [.. accounts.Select(a => Listed(a, records[a.Id]))],
            Figures([.. followed.Select(a => records[a.Id])]),
            groups);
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
        var records = entries.Select(e => new AccountRecord(e.RecordedOn, e.ValueBefore, e.Contribution)).ToList();
        return new AccountDetailResponse(
            Listed(account, records),
            [.. entries.Select(e => new AccountRecordResponse(e.Id, e.RecordedOn, e.ValueBefore, e.Contribution, e.ValueBefore + e.Contribution, e.CreatedBy))]);
    }

    private static AccountResponse Listed(Account account, IEnumerable<AccountRecord> records)
    {
        var history = records.ToList();
        var latest = history.Count > 0 ? Latest(history) : (AccountRecord?)null;
        return new AccountResponse(
            account.Id, account.Name, account.Kind, account.Institution, account.OwnerMemberId, account.FollowsReturn,
            account.FixedMonthlyContribution, account.ArchivedAt is not null, latest?.On, latest?.ValueAfter ?? 0m,
            account.FollowsReturn ? Figures([history]) : null);
    }

    private static AccountRecord Latest(IEnumerable<AccountRecord> records) => records.MaxBy(r => r.On);

    private static ReturnsResponse Figures(IReadOnlyList<IEnumerable<AccountRecord>> accounts)
    {
        var figures = Returns.Pooled(accounts);
        return new ReturnsResponse(figures.PutIn, figures.Value, figures.Gain, figures.GainShare, figures.Xirr, Returns.RecentXirr(accounts));
    }
}
