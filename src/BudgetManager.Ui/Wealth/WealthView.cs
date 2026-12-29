using BudgetManager.Contracts.Wealth;
using BudgetManager.Domain.Accounts;
using BudgetManager.Domain.Wealth;

namespace BudgetManager.Ui.Wealth;

/// <summary>The months «Patrimonio · Resumen» shows (#179, the user's choice): the chart and the change under net worth.</summary>
public enum WealthPeriod
{
    /// <summary>The last 12 months, ending this month (the screen opens on it).</summary>
    TwelveMonths,

    /// <summary>This calendar year, from January; its change counts from last December's end.</summary>
    ThisYear,

    /// <summary>Every month since the first record.</summary>
    All,
}

/// <summary>A month on the chart: net worth at its end, and its change from the month before (null for the first one noted).</summary>
public sealed record NetWorthPoint(DateOnly Month, decimal NetWorth, decimal? Change);

/// <summary>
/// A line under a kind: an account, or a provider's accounts as one line that opens to them (<see cref="Accounts"/>,
/// more than one). <see cref="Value"/> counts for net worth (what is owed, negative); <see cref="Change"/> is this month's,
/// in the same terms (null when it has no value from before this month).
/// </summary>
public sealed record WealthLine(string Name, string? Detail, string Owners, decimal Value, decimal? Change, DateOnly? LatestOn, IReadOnlyList<WealthLine> Accounts);

/// <summary>A kind of account (D35's groups) with its lines and its total, for net worth (what is owed, negative).</summary>
public sealed record WealthKind(string Key, string Name, decimal Total, IReadOnlyList<WealthLine> Lines, bool ShowsReview);

/// <summary>
/// «Patrimonio · Resumen» worked out (D35, #179) from <c>GET /api/wealth</c>: net worth and its changes, the chart's
/// months, «En qué está», and the active accounts by kind, a provider's accounts as one line.
/// </summary>
public sealed class WealthView
{
    /// <summary>D35's kinds, in the order the screen lists them, and which account kinds each holds.</summary>
    private static readonly (string Key, string Name, AccountKind[] Kinds)[] KindsShown =
    [
        ("available", "Disponible", [AccountKind.Bank, AccountKind.Cash]),
        ("savings", "Ahorro y fondos", [AccountKind.Savings]),
        ("investments", "Inversiones", [AccountKind.Investment]),
        ("pensions", "Pensiones", [AccountKind.Pension]),
        ("assets", "Bienes", [AccountKind.Asset]),
        ("debts", "Deudas", [AccountKind.CreditCard, AccountKind.Debt]),
    ];

    private WealthView(decimal netWorth, decimal? monthChange, decimal? periodChange, DateOnly? periodFrom, IReadOnlyList<NetWorthPoint> chart, IReadOnlyList<WealthKind> kinds)
    {
        NetWorth = netWorth;
        MonthChange = monthChange;
        PeriodChange = periodChange;
        PeriodFrom = periodFrom;
        Chart = chart;
        Kinds = kinds;
    }

    public decimal NetWorth { get; }

    /// <summary>This month's change: net worth now minus at last month's end; null with no month before.</summary>
    public decimal? MonthChange { get; }

    /// <summary>The period's change (net worth now minus at <see cref="PeriodFrom"/>'s end); null with nothing before.</summary>
    public decimal? PeriodChange { get; }

    /// <summary>The month the period's change counts from (its end), when it isn't the one asked for (history too short).</summary>
    public DateOnly? PeriodFrom { get; }

    /// <summary>The chart's months, oldest first.</summary>
    public IReadOnlyList<NetWorthPoint> Chart { get; }

    /// <summary>The kinds with active accounts, in D35's order.</summary>
    public IReadOnlyList<WealthKind> Kinds { get; }

    /// <summary>Whether there is an active account to show (else the screen says there are none yet).</summary>
    public bool Empty => Kinds.Count == 0;

    /// <summary>What the family has, the share «En qué está» counts each kind against.</summary>
    public decimal Held => Kinds.Where(k => k.Total > 0).Sum(k => k.Total);

    /// <param name="names">The members' names by id, for the owners (a missing one reads «—»).</param>
    /// <param name="thisMonth">This month's first day (the family's date), where the period ends.</param>
    public static WealthView Of(WealthResponse wealth, IReadOnlyDictionary<Guid, string> names, DateOnly thisMonth, WealthPeriod period)
    {
        ArgumentNullException.ThrowIfNull(wealth);
        ArgumentNullException.ThrowIfNull(names);
        var months = wealth.Months;
        var byMonth = months.ToDictionary(m => m.Month, m => m.NetWorth);
        var points = months.Select((m, i) => new NetWorthPoint(m.Month, m.NetWorth, i == 0 ? null : m.NetWorth - months[i - 1].NetWorth)).ToList();
        var from = period switch
        {
            WealthPeriod.TwelveMonths => thisMonth.AddMonths(-12),
            WealthPeriod.ThisYear => new DateOnly(thisMonth.Year - 1, 12, 1),
            _ => (DateOnly?)null,
        };
        var chart = points.Where(p => from is not { } start || p.Month > start).ToList();
        var (periodChange, periodFrom) = Change(byMonth, months, from);
        var monthChange = byMonth.TryGetValue(thisMonth.AddMonths(-1), out var lastMonth) && byMonth.TryGetValue(thisMonth, out var now) ? now - lastMonth : (decimal?)null;

        var active = wealth.Accounts.Where(a => !a.Archived).ToList();
        var kinds = KindsShown
            .Select(k => (k.Key, k.Name, Accounts: active.Where(a => k.Kinds.Contains(a.Kind)).ToList()))
            .Where(k => k.Accounts.Count > 0)
            .Select(k =>
            {
                var lines = Institutions.Grouped(k.Accounts, a => a.Institution)
                    .SelectMany(g => g.Key is null || g.Count() == 1
                        ? g.Select(a => Line(a, names, g.Key))
                        : [Group(g.Key, [.. g.Select(a => Line(a, names, null))])])
                    .ToList();
                return new WealthKind(k.Key, k.Name, lines.Sum(l => l.Value), lines, ShowsReview: k.Key == "assets");
            })
            .ToList();
        return new WealthView(wealth.NetWorth, monthChange, periodChange, periodFrom, chart, kinds);
    }

    /// <summary>
    /// Net worth now minus at the end of <paramref name="from"/> (the first month noted when that is later, or for the
    /// whole history), and that month when it isn't the one asked for.
    /// </summary>
    private static (decimal?, DateOnly?) Change(Dictionary<DateOnly, decimal> byMonth, IReadOnlyList<NetWorthMonthResponse> months, DateOnly? from)
    {
        if (months.Count == 0)
        {
            return (null, null);
        }

        var now = months[^1].NetWorth;
        if (from is { } asked && byMonth.TryGetValue(asked, out var then))
        {
            return (now - then, null);
        }

        return months.Count > 1 ? (now - months[0].NetWorth, months[0].Month) : (null, null);
    }

    private static WealthLine Line(AccountResponse a, IReadOnlyDictionary<Guid, string> names, string? institution)
    {
        var sign = Domain.Wealth.NetWorth.IsOwed(a.Kind) ? -1m : 1m;
        return new WealthLine(
            a.Name, institution, a.OwnerMemberId is { } owner ? names.GetValueOrDefault(owner, "—") : "Familia",
            sign * a.Value, a.ValueAtMonthStart is { } start ? sign * (a.Value - start) : null, a.LatestOn, []);
    }

    private static WealthLine Group(string institution, IReadOnlyList<WealthLine> accounts) =>
        new(
            institution, null, string.Join(", ", accounts.Select(a => a.Owners).Distinct()),
            accounts.Sum(a => a.Value), accounts.All(a => a.Change is not null) ? accounts.Sum(a => a.Change!.Value) : null,
            accounts.Max(a => a.LatestOn), accounts);
}
