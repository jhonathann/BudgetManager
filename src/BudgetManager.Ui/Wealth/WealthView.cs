using BudgetManager.Contracts.Wealth;
using BudgetManager.Domain.Wealth;
using BudgetManager.Ui.Shell;

namespace BudgetManager.Ui.Wealth;

/// <summary>
/// A line under a class: an account, or a provider's accounts as one line that opens to them (<see cref="Institution"/>,
/// <see cref="Accounts"/>). <see cref="Value"/> counts for net worth (what is owed, negative); <see cref="Change"/> is
/// this month's, in the same terms (null without a value from before this month). A provider's <see cref="LatestOn"/>
/// is its least recent (when something is due for a fresh value), none when one of them has none yet. An account's
/// line keeps the <see cref="Account"/> it shows (its actions act on it); a provider's has none.
/// </summary>
public sealed record WealthLine(
    string Name, string? Detail, string Owners, decimal Value, decimal? Change, DateOnly? LatestOn,
    string? Institution, IReadOnlyList<WealthLine> Accounts, AccountResponse? Account = null)
{
    public bool IsGroup => Institution is not null;
}

/// <summary>
/// A class of accounts (D35, <see cref="AccountClass"/>) with its lines and its total, for net worth (what is owed,
/// negative), its share of what the family has as it reads (null for debts when it has nothing), and its part of it,
/// for its bar (0 to 1; more shows full).
/// </summary>
public sealed record WealthSection(AccountClass Class, decimal Total, string? Share, decimal Part, IReadOnlyList<WealthLine> Lines)
{
    /// <summary>The Spanish name D35 gives it.</summary>
    public string Name => NameOf(Class);

    /// <summary>Its key in the markup and budget.css: <c>wealth-class-available</c>, …</summary>
    public string Key => Names(Class).Key;

    /// <summary>The Spanish name D35 gives a class («Actualizar saldos» lists the accounts by class too).</summary>
    public static string NameOf(AccountClass accountClass) => Names(accountClass).Name;

    /// <summary>Whether its last column says when a value was last set (an asset's value is set, not earned).</summary>
    public bool ShowsReview => Class == AccountClass.Assets;

    // Written out for each class, so a class renamed or added can't change a screen's name or colour unseen.
    private static (string Name, string Key) Names(AccountClass accountClass) => accountClass switch
    {
        AccountClass.Available => ("Disponible", "available"),
        AccountClass.Savings => ("Ahorro y fondos", "savings"),
        AccountClass.Investments => ("Inversiones", "investments"),
        AccountClass.Pensions => ("Pensiones", "pensions"),
        AccountClass.Assets => ("Bienes", "assets"),
        AccountClass.Debts => ("Deudas", "debts"),
        _ => throw new InvalidOperationException($"No name for {accountClass}."),
    };
}

/// <summary>
/// «Patrimonio · Resumen» worked out (D35, #179) from <c>GET /api/wealth</c>: net worth and its changes over the period
/// (Domain's <see cref="NetWorthChanges"/>), «En qué está», and the active accounts by class
/// (<see cref="AccountClasses"/>), a provider's accounts as one line (<see cref="Institutions"/>); and, for an admin,
/// the archived accounts.
/// </summary>
public sealed class WealthView
{
    private WealthView(decimal netWorth, NetWorthChanges changes, IReadOnlyList<WealthSection> sections, IReadOnlyList<AccountResponse> archived)
    {
        NetWorth = netWorth;
        Changes = changes;
        Sections = sections;
        Archived = archived;
    }

    public decimal NetWorth { get; }

    public NetWorthChanges Changes { get; }

    /// <summary>The classes with active accounts, in D35's order.</summary>
    public IReadOnlyList<WealthSection> Sections { get; }

    /// <summary>Whether there is an active account to show (else the screen says there are none yet).</summary>
    public bool Empty => Sections.Count == 0;

    /// <summary>The archived accounts, as the API lists them (an admin restores them).</summary>
    public IReadOnlyList<AccountResponse> Archived { get; }

    /// <summary>
    /// The institutions the accounts use, archived ones' too, each once (capitals ignored, as the groups) and in the
    /// groups' order: the account form suggests them.
    /// </summary>
    public static IReadOnlyList<string> InstitutionsOf(IEnumerable<AccountResponse> accounts) =>
        [.. Institutions.Grouped(accounts, a => a.Institution).Where(g => g.Key is not null).Select(g => g.Key!)];

    /// <param name="names">The members' names by id, for the owners (a missing one reads «—»).</param>
    public static WealthView Of(WealthResponse wealth, IReadOnlyDictionary<Guid, string> names, WealthPeriod period)
    {
        ArgumentNullException.ThrowIfNull(wealth);
        ArgumentNullException.ThrowIfNull(names);
        var changes = NetWorthChanges.Of([.. wealth.Months.Select(m => (m.Month, m.NetWorth))], period);
        var active = wealth.Accounts.Where(a => !a.Archived).ToList();
        var classes = AccountClasses.Ordered
            .Select(c => (Class: c, Lines: Lines([.. active.Where(a => AccountClasses.Of(a.Kind) == c)], names)))
            .Where(c => c.Lines.Count > 0)
            .Select(c => (c.Class, c.Lines, Total: c.Lines.Sum(l => l.Value)))
            .ToList();

        // What the family has: its classes' shares add up to 100 (the app's rule); debts, a share of it alone, a small
        // one «< 1 %» too.
        var held = classes.Where(c => c.Total > 0).ToList();
        var whole = held.Sum(c => c.Total);
        var percents = WholePercents.Of([.. held.Select(c => c.Total)]);
        var sections = classes.Select(c =>
        {
            var at = held.FindIndex(h => h.Class == c.Class);
            var part = whole > 0 ? Math.Abs(c.Total) / whole : 0m;
            var share = at >= 0 ? WholePercents.Text(percents[at], c.Total, whole)
                : whole > 0 ? WholePercents.Text((int)Math.Round(part * 100, MidpointRounding.AwayFromZero), Math.Abs(c.Total), decimal.MaxValue)
                : null;
            return new WealthSection(c.Class, c.Total, share, part, c.Lines);
        }).ToList();
        return new WealthView(wealth.NetWorth, changes, sections, [.. wealth.Accounts.Where(a => a.Archived)]);
    }

    private static List<WealthLine> Lines(List<AccountResponse> accounts, IReadOnlyDictionary<Guid, string> names) =>
        [.. Institutions.Grouped(accounts, a => a.Institution)
            .SelectMany(g => g.Key is null || g.Count() == 1
                ? g.Select(a => Line(a, names, g.Key))
                : [Group(g.Key, [.. g.Select(a => Line(a, names, null))])])];

    private static WealthLine Line(AccountResponse a, IReadOnlyDictionary<Guid, string> names, string? institution) =>
        new(
            a.Name, institution, AccountLabels.Owner(a.OwnerMemberId, names),
            Domain.Wealth.NetWorth.Counted(a.Kind, a.Value), a.ValueAtMonthStart is { } start ? Domain.Wealth.NetWorth.Counted(a.Kind, a.Value - start) : null,
            a.LatestOn, null, [], a);

    private static WealthLine Group(string institution, IReadOnlyList<WealthLine> accounts) =>
        new(
            institution, null, string.Join(", ", accounts.Select(a => a.Owners).Distinct()),
            accounts.Sum(a => a.Value), accounts.All(a => a.Change is not null) ? accounts.Sum(a => a.Change!.Value) : null,
            accounts.Any(a => a.LatestOn is null) ? null : accounts.Min(a => a.LatestOn), institution, accounts);
}
