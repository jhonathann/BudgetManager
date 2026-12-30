namespace BudgetManager.Domain.Wealth;

/// <summary>An account that may get a part of the month's savings: its institution (its group) and its XIRR since the start (null: none yet).</summary>
public readonly record struct SplitAccount(Guid Id, string? Institution, decimal? Xirr);

/// <summary>
/// «Repartir el ahorro» (D35, #183, the user's choices): the month's savings, less the fixed monthly contributions, in
/// two steps, as the family's sheet did: first between the institutions, by the simple average of their accounts' XIRRs, then
/// in each between its accounts, by theirs. So an institution with many accounts gets no more for having them.
/// <list type="bullet">
/// <item>An account whose XIRR is 0, negative or not known yet gets nothing, and an institution whose average isn't more
/// than 0 neither: their part goes to the others. An XIRR not known yet doesn't count in the average; a negative one does.</item>
/// <item>The parts are whole pesos that add up to the amount's whole pesos: each is rounded down, and the pesos left go one
/// each to the parts that lost the most.</item>
/// </list>
/// </summary>
public static class SavingsSplit
{
    /// <summary>What there is to split, in whole pesos: the month's savings less the fixed contributions, 0 when they take it all.</summary>
    public static decimal ToSplit(decimal savings, IEnumerable<decimal> fixedContributions) =>
        Math.Max(0m, decimal.Floor(savings - fixedContributions.Sum()));

    /// <summary>Each account's part of <paramref name="amount"/>, only for those that get one.</summary>
    public static IReadOnlyDictionary<Guid, decimal> Of(decimal amount, IEnumerable<SplitAccount> accounts)
    {
        var pesos = Math.Max(0m, decimal.Floor(amount));
        var groups = Institutions.Grouped(accounts.Where(a => a.Xirr is not null), a => a.Institution)
            .Select(g => (Average: g.Average(a => a.Xirr!.Value), Earning: g.Where(a => a.Xirr > 0m).ToList()))
            .Where(g => g.Average > 0m)
            .ToList();
        var averages = groups.Sum(g => g.Average);
        var parts = groups
            .SelectMany(g => g.Earning.Select(a => (a.Id, Exact: pesos * (g.Average / averages) * (a.Xirr!.Value / g.Earning.Sum(e => e.Xirr!.Value)))))
            .Select(p => (p.Id, Whole: decimal.Floor(p.Exact), Lost: p.Exact - decimal.Floor(p.Exact)))
            .OrderByDescending(p => p.Lost)
            .ToList();
        var left = pesos - parts.Sum(p => p.Whole);
        return parts
            .Select((p, i) => (p.Id, Part: i < left ? p.Whole + 1m : p.Whole))
            .Where(p => p.Part > 0m)
            .ToDictionary(p => p.Id, p => p.Part);
    }
}
