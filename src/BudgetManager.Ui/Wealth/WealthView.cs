using BudgetManager.Contracts.Wealth;
using BudgetManager.Domain.Wealth;
using BudgetManager.Ui.Shell;

namespace BudgetManager.Ui.Wealth;

/// <summary>
/// A line under a group: an account (<see cref="Account"/>), or a provider's accounts as one line that opens to them
/// (<see cref="Institution"/>, <see cref="Accounts"/>). <see cref="Value"/> counts for net worth (what is owed,
/// negative); <see cref="Change"/> is this month's, in the same terms (null without a value from before this month).
/// A provider's <see cref="LatestOn"/> is its least recent (when something is due for a fresh value).
/// </summary>
public sealed record WealthLine(
    string Name, string? Detail, string Owners, decimal Value, decimal? Change, DateOnly? LatestOn,
    AccountResponse? Account, string? Institution, IReadOnlyList<WealthLine> Accounts)
{
    public bool IsGroup => Institution is not null;
}

/// <summary>
/// A group of accounts (D35, <see cref="AccountGroup"/>) with its lines and its total, for net worth (what is owed,
/// negative), and its share of what the family has (null for debts when it has nothing).
/// </summary>
public sealed record WealthSection(AccountGroup Group, decimal Total, string? Share, IReadOnlyList<WealthLine> Lines)
{
    /// <summary>The Spanish name D35 gives it.</summary>
    public string Name => Group switch
    {
        AccountGroup.Available => "Disponible",
        AccountGroup.Savings => "Ahorro y fondos",
        AccountGroup.Investments => "Inversiones",
        AccountGroup.Pensions => "Pensiones",
        AccountGroup.Assets => "Bienes",
        _ => "Deudas",
    };

    /// <summary>Its key in the markup and budget.css: <c>wealth-group-available</c>, …</summary>
    public string Key => Group.ToString().ToLowerInvariant();

    /// <summary>Whether its last column says when a value was last set (an asset's value is set, not earned).</summary>
    public bool ShowsReview => Group == AccountGroup.Assets;
}

/// <summary>
/// «Patrimonio · Resumen» worked out (D35, #179) from <c>GET /api/wealth</c>: net worth and its changes over the period
/// (Domain's <see cref="NetWorthChanges"/>), «En qué está», and the active accounts by group
/// (<see cref="AccountGroups"/>), a provider's accounts as one line (<see cref="Institutions"/>).
/// </summary>
public sealed class WealthView
{
    private WealthView(decimal netWorth, NetWorthChanges changes, IReadOnlyList<WealthSection> sections)
    {
        NetWorth = netWorth;
        Changes = changes;
        Sections = sections;
    }

    public decimal NetWorth { get; }

    public NetWorthChanges Changes { get; }

    /// <summary>The groups with active accounts, in D35's order.</summary>
    public IReadOnlyList<WealthSection> Sections { get; }

    /// <summary>Whether there is an active account to show (else the screen says there are none yet).</summary>
    public bool Empty => Sections.Count == 0;

    /// <param name="names">The members' names by id, for the owners (a missing one reads «—»).</param>
    public static WealthView Of(WealthResponse wealth, IReadOnlyDictionary<Guid, string> names, NetWorthPeriod period)
    {
        ArgumentNullException.ThrowIfNull(wealth);
        ArgumentNullException.ThrowIfNull(names);
        var changes = NetWorthChanges.Of([.. wealth.Months.Select(m => (m.Month, m.NetWorth))], period);
        var active = wealth.Accounts.Where(a => !a.Archived).ToList();
        var groups = AccountGroups.Ordered
            .Select(g => (Group: g, Lines: Lines([.. active.Where(a => AccountGroups.Of(a.Kind) == g)], names)))
            .Where(g => g.Lines.Count > 0)
            .Select(g => (g.Group, g.Lines, Total: g.Lines.Sum(l => l.Value)))
            .ToList();

        // What the family has: its groups' shares add up to 100 (the app's rule); debts, a share of it alone.
        var held = groups.Where(g => g.Total > 0).ToList();
        var whole = held.Sum(g => g.Total);
        var percents = WholePercents.Of([.. held.Select(g => g.Total)]);
        var sections = groups.Select(g =>
        {
            var at = held.FindIndex(h => h.Group == g.Group);
            var share = at >= 0 ? WholePercents.Text(percents[at], g.Total, whole)
                : whole > 0 ? Formats.WholePercent(Math.Abs(g.Total) / whole)
                : null;
            return new WealthSection(g.Group, g.Total, share, g.Lines);
        }).ToList();
        return new WealthView(wealth.NetWorth, changes, sections);
    }

    private static List<WealthLine> Lines(List<AccountResponse> accounts, IReadOnlyDictionary<Guid, string> names) =>
        [.. Institutions.Grouped(accounts, a => a.Institution)
            .SelectMany(g => g.Key is null || g.Count() == 1
                ? g.Select(a => Line(a, names, g.Key))
                : [Group(g.Key, [.. g.Select(a => Line(a, names, null))])])];

    private static WealthLine Line(AccountResponse a, IReadOnlyDictionary<Guid, string> names, string? institution) =>
        new(
            a.Name, institution, a.OwnerMemberId is { } owner ? names.GetValueOrDefault(owner, "—") : "Familia",
            Domain.Wealth.NetWorth.Counted(a.Kind, a.Value), a.ValueAtMonthStart is { } start ? Domain.Wealth.NetWorth.Counted(a.Kind, a.Value - start) : null,
            a.LatestOn, a, null, []);

    private static WealthLine Group(string institution, IReadOnlyList<WealthLine> accounts) =>
        new(
            institution, null, string.Join(", ", accounts.Select(a => a.Owners).Distinct()),
            accounts.Sum(a => a.Value), accounts.All(a => a.Change is not null) ? accounts.Sum(a => a.Change!.Value) : null,
            accounts.Min(a => a.LatestOn), null, institution, accounts);
}
