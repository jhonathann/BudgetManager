using BudgetManager.Contracts.Wealth;
using BudgetManager.Domain.Accounts;
using BudgetManager.Domain.Refusals;
using BudgetManager.Domain.Wealth;

namespace BudgetManager.Infrastructure.Wealth;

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

    /// <summary>This month's first day, by the family's date.</summary>
    public static DateOnly ThisMonth(TimeProvider time)
    {
        var today = Dates.FamilyToday(time);
        return new DateOnly(today.Year, today.Month, 1);
    }

    public static ReturnsResponse Figures(IReadOnlyList<IEnumerable<AccountRecord>> accounts)
    {
        var figures = Returns.Pooled(accounts);
        return new ReturnsResponse(figures.PutIn, figures.Value, figures.Gain, figures.GainShare, figures.Xirr, Returns.RecentXirr(accounts));
    }

    /// <summary>A record as the screens show it, its value after from Domain.</summary>
    public static AccountEntryResponse Entry(AccountEntry e) =>
        new(e.Id, e.RecordedOn, e.ValueBefore, e.Contribution, e.Record.ValueAfter, e.CreatedBy, e.CreatedAt);
}
