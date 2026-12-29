namespace BudgetManager.Domain.Wealth;

/// <summary>
/// How «Patrimonio» groups accounts by their institution (D35): institutions differing only in capitals are one group,
/// named as its first account writes it; the groups by name, letter by letter, the accounts without an institution
/// last. Letter by letter on purpose (the user's choice): the server runs without language data, where a culture's
/// comparison is this one anyway, so an accented first letter («Ávila») sorts after Z, and accents tell names apart.
/// </summary>
public static class Institutions
{
    public static readonly StringComparer Comparer = StringComparer.OrdinalIgnoreCase;

    /// <summary>The accounts' groups in the order they are shown, each keeping the accounts' order.</summary>
    public static IEnumerable<IGrouping<string?, T>> Grouped<T>(IEnumerable<T> accounts, Func<T, string?> institution) =>
        accounts.GroupBy(institution, Comparer).OrderBy(g => g.Key is null).ThenBy(g => g.Key, Comparer);
}
