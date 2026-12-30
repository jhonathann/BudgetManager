using BudgetManager.Domain.Rounding;

namespace BudgetManager.Domain.Wealth;

/// <summary>An account that shares the month's savings: its institution (its group) and its XIRR since the start (null: none yet).</summary>
public readonly record struct SplitAccount(Guid Id, string? Institution, decimal? Xirr);

/// <summary>
/// «Repartir el ahorro» (D35, #183, the user's choices): the month's savings, less the fixed monthly contributions, in
/// two steps, as the family's sheet did: first between the institutions, by the simple average of their accounts' XIRRs, then
/// in each between its accounts, by theirs. So an institution with many accounts gets no more for having them.
/// <list type="bullet">
/// <item>An account with a fixed contribution shares none of it, so it doesn't count in its institution's average (<see cref="Shares"/>).</item>
/// <item>An account whose XIRR is 0, negative or not known yet gets nothing, and an institution whose average isn't more
/// than 0 neither: their part goes to the others. An XIRR not known yet doesn't count in the average; a negative one does.</item>
/// <item>The parts are whole pesos that add up to the amount's whole pesos (<see cref="WholeParts"/>).</item>
/// </list>
/// </summary>
public static class SavingsSplit
{
    /// <summary>Whether an account shares the savings: its return is followed, and it has no fixed monthly contribution.</summary>
    public static bool Shares(bool followsReturn, decimal? fixedContribution) => followsReturn && fixedContribution is null;

    /// <summary>The least that can be split: a peso.</summary>
    public static readonly decimal Least = 1m;

    /// <summary>What is split of an amount: its whole pesos.</summary>
    public static decimal Whole(decimal amount) => decimal.Floor(amount);

    /// <summary>What there is to split, in whole pesos: the month's savings less the fixed contributions, 0 when they take it all.</summary>
    public static decimal ToSplit(decimal savings, decimal fixedContributions) => Math.Max(0m, Whole(savings - fixedContributions));

    /// <summary>Whether any of the accounts can get a part.</summary>
    public static bool AnyEarning(IEnumerable<SplitAccount> accounts) => Earning(accounts).Count > 0;

    /// <summary>Each account's part of <paramref name="amount"/>, only for those that get one.</summary>
    public static IReadOnlyDictionary<Guid, decimal> Of(decimal amount, IEnumerable<SplitAccount> accounts)
    {
        var earning = Earning(accounts);
        var parts = WholeParts.Of(Math.Max(0m, Whole(amount)), [.. earning.Select(e => e.Weight)]);
        return earning.Select((e, i) => (e.Id, Part: parts[i])).Where(p => p.Part > 0m).ToDictionary(p => p.Id, p => p.Part);
    }

    /// <summary>
    /// The day an account's part was noted, so it isn't offered again: its first contribution of the month (its first
    /// day), whatever its amount and even from before the split was calculated (the user's choice). Null when there is none yet.
    /// </summary>
    public static DateOnly? NotedOn(DateOnly month, IEnumerable<AccountRecord> records)
    {
        var next = month.AddMonths(1);
        return records.Where(r => r.Contribution > 0m && r.On >= month && r.On < next).Min(r => (DateOnly?)r.On);
    }

    // The accounts that get a part, each weighing its share of its institution's average.
    private static List<(Guid Id, decimal Weight)> Earning(IEnumerable<SplitAccount> accounts) =>
        [.. Institutions.Grouped(accounts.Where(a => a.Xirr is not null), a => a.Institution)
            .Select(g => (Average: g.Average(a => a.Xirr!.Value), Earning: g.Where(a => a.Xirr > 0m).ToList()))
            .Where(g => g.Average > 0m)
            .SelectMany(g => g.Earning.Select(a => (a.Id, g.Average * (a.Xirr!.Value / g.Earning.Sum(e => e.Xirr!.Value)))))];
}
