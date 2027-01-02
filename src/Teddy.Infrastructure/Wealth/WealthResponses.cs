using Teddy.Contracts.Wealth;
using Teddy.Domain.Accounts;
using Teddy.Domain.Wealth;

namespace Teddy.Infrastructure.Wealth;

/// <summary>How «Patrimonio»'s services answer: an account, its figures, a record (D35).</summary>
internal static class WealthResponses
{
    /// <summary>An account as the screens list it, from its records, this month being <paramref name="thisMonth"/> (its first day).</summary>
    public static AccountResponse Listed(Account account, IEnumerable<AccountRecord> records, DateOnly thisMonth)
    {
        var history = records.ToList();
        var latest = AccountRecord.Latest(history);
        return new AccountResponse(
            account.Id, account.Name, account.Kind, account.Institution, account.OwnerMemberId, account.FollowsReturn,
            account.FixedMonthlyContribution, account.ArchivedAt is not null, latest?.On, latest?.ValueAfter ?? 0m,
            account.FollowsReturn ? Figures([history]) : null,
            AccountRecord.LatestBy(history, thisMonth.AddDays(-1))?.ValueAfter);
    }


    public static ReturnsResponse Figures(IReadOnlyList<IEnumerable<AccountRecord>> accounts)
    {
        var figures = Returns.Pooled(accounts);
        return new ReturnsResponse(
            figures.PutIn, figures.Value, figures.Gain, figures.GainShare, figures.Xirr, Returns.RecentXirr(accounts), Returns.TwelveMonthsXirr(accounts),
            Returns.Volatility(accounts), Returns.TwelveMonthsVolatility(accounts));
    }

    /// <summary>A record with what the account had earned by then and its change since the one before (none for an account not followed).</summary>
    public static AccountEntryFiguresResponse EntryFigures(AccountEntry e, RecordFigures? figures) =>
        new(Entry(e), figures?.ToDate.Gain, figures?.ToDate.Xirr, figures?.Change, figures?.ChangeShare);

    /// <summary>What was put in and the value at each month's end, as the charts read them.</summary>
    public static IReadOnlyList<InvestedMonthResponse> Months(IEnumerable<InvestedMonth> months) =>
        [.. months.Select(m => new InvestedMonthResponse(m.Month, m.PutIn, m.Value))];

    /// <summary>A record as the screens show it, its value after from Domain.</summary>
    public static AccountEntryResponse Entry(AccountEntry e) =>
        new(e.Id, e.RecordedOn, e.ValueBefore, e.Contribution, e.Record.ValueAfter, e.CreatedBy, e.CreatedAt);
}
