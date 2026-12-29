namespace BudgetManager.Domain.Wealth;

/// <summary>
/// How «Patrimonio» groups accounts by their institution (D35): institutions differing only in capitals are one group,
/// named as its first account writes it; the groups by name, the accounts without an institution last.
/// </summary>
public static class Institutions
{
    public static readonly StringComparer Comparer = StringComparer.InvariantCultureIgnoreCase;

    /// <summary>The accounts' groups in the order they are shown, each keeping the accounts' order.</summary>
    public static IEnumerable<IGrouping<string?, T>> Grouped<T>(IEnumerable<T> accounts, Func<T, string?> institution) =>
        accounts.GroupBy(institution, Comparer).OrderBy(g => g.Key is null).ThenBy(g => g.Key, Comparer);
}
