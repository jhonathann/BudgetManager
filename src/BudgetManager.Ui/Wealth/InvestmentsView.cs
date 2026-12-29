using BudgetManager.Contracts.Wealth;
using BudgetManager.Domain.Wealth;
using BudgetManager.Ui.Shell;

namespace BudgetManager.Ui.Wealth;

/// <summary>A followed account on «Inversiones»: the account, its owner as it reads, and what it earned.</summary>
public sealed record InvestmentLine(AccountResponse Account, string Owner, ReturnsResponse Returns);

/// <summary>
/// A group of followed accounts (an institution's, or those without one, <see cref="Name"/> null), what they earned
/// together (their flows pooled, D35) and each account, archived ones too, so the lines add up to the group.
/// </summary>
public sealed record InvestmentGroup(string? Name, ReturnsResponse Returns, IReadOnlyList<InvestmentLine> Accounts);

/// <summary>
/// «Patrimonio · Inversiones» worked out (D35, #180) from <c>GET /api/wealth</c>: what every followed account earned
/// together, the months its chart shows for the period (<see cref="WealthPeriods"/>), and the accounts by group, in
/// the API's order (by institution, those without one last).
/// </summary>
public sealed class InvestmentsView
{
    private InvestmentsView(ReturnsResponse total, IReadOnlyList<InvestedMonthResponse> chart, IReadOnlyList<InvestmentGroup> groups)
    {
        Total = total;
        Chart = chart;
        Groups = groups;
    }

    public ReturnsResponse Total { get; }

    /// <summary>The months to chart, oldest first: what was put in and the value at each one's end.</summary>
    public IReadOnlyList<InvestedMonthResponse> Chart { get; }

    public IReadOnlyList<InvestmentGroup> Groups { get; }

    /// <summary>Whether no account's return is followed (the tab then says how one is).</summary>
    public bool Empty => Groups.Count == 0;

    /// <param name="names">The members' names by id, for the owners (<see cref="AccountLabels.Owner"/>).</param>
    public static InvestmentsView Of(WealthResponse wealth, IReadOnlyDictionary<Guid, string> names, WealthPeriod period)
    {
        ArgumentNullException.ThrowIfNull(wealth);
        ArgumentNullException.ThrowIfNull(names);
        var accounts = wealth.Accounts.ToDictionary(a => a.Id);
        var groups = wealth.FollowedGroups
            .Select(g => new InvestmentGroup(g.Institution, g.Returns, [.. g.AccountIds.Select(id => Line(accounts[id], names))]))
            .ToList();
        return new InvestmentsView(wealth.Followed, WealthPeriods.Charted(wealth.FollowedMonths, m => m.Month, period), groups);
    }

    /// <summary>A gain with its sign, and its share of what was put in when there is one: «+ $ 150.000 (+12,4 %)».</summary>
    public static string Gain(ReturnsResponse returns)
    {
        ArgumentNullException.ThrowIfNull(returns);
        return Formats.SignedMoney(returns.Gain) + (returns.GainShare is { } share ? $" ({Formats.SignedRate(share)})" : "");
    }

    // A followed account always has its figures (the API's rule).
    private static InvestmentLine Line(AccountResponse account, IReadOnlyDictionary<Guid, string> names) =>
        new(account, AccountLabels.Owner(account.OwnerMemberId, names), account.Returns!);
}
