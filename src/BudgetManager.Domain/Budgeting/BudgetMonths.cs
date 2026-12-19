namespace BudgetManager.Domain.Budgeting;

/// <summary>
/// Which months the budget covers and which categories a month lists (D14, #26), for the monthly view:
/// <list type="bullet">
/// <item>The budget starts at the first month with saved shares (<see cref="Start"/>): each category starts it with
/// its opening balance, and the carry-over runs month by month from there (<see cref="Series"/>). Months before it
/// carry nothing.</item>
/// <item>A month lists each active category from the first month it holds anything (an opening balance, from the
/// start; a share; movements) on; an archived one only while it has a balance or had movements (<see cref="Listed"/>).</item>
/// </list>
/// </summary>
public static class BudgetMonths
{
    /// <summary>The first month with saved shares; null when none is saved.</summary>
    public static DateOnly? Start(IEnumerable<BudgetAllocation> saved)
    {
        ArgumentNullException.ThrowIfNull(saved);
        return saved.Select(a => (DateOnly?)a.Month).Min();
    }

    /// <summary>
    /// Each month from the start of the budget to <paramref name="month"/> (first days), with the shares in force for
    /// it (<see cref="AllocationShares.InForce"/>); none when the budget starts later, or hasn't started.
    /// </summary>
    public static IReadOnlyList<(DateOnly Month, IReadOnlyDictionary<Guid, decimal> Shares)> Series(IReadOnlyCollection<BudgetAllocation> saved, DateOnly month)
    {
        List<(DateOnly, IReadOnlyDictionary<Guid, decimal>)> months = [];
        for (var m = Start(saved) ?? month.AddMonths(1); m <= month; m = m.AddMonths(1))
        {
            months.Add((m, AllocationShares.InForce(saved, m).Shares));
        }

        return months;
    }

    /// <summary>
    /// Whether the last of <paramref name="months"/> lists a category. An active one is listed from the first month it
    /// holds anything on: from the start when it has an opening balance (by definition, what it had when the budget
    /// started), else from its first month with a share or movements, so an empty new category appears once it gets
    /// one, and a category never vanishes and comes back. An archived one is listed while it has a balance or had
    /// movements that month (data-model.md, decision 8). Hiding a category doesn't change what it carries.
    /// </summary>
    /// <param name="openingBalance">The category's opening balance.</param>
    /// <param name="months">Each month of the budget up to the one asked about (the last): the category's share in
    /// force, and whether it had movements.</param>
    /// <param name="archived">Whether the category is archived.</param>
    /// <param name="remaining">What it has left at the end of the last month.</param>
    public static bool Listed(decimal openingBalance, IReadOnlyList<(decimal Share, bool HadMovements)> months, bool archived, decimal remaining)
    {
        ArgumentNullException.ThrowIfNull(months);
        if (months.Count == 0)
        {
            throw new ArgumentException("List the months up to the one asked about.", nameof(months));
        }

        return archived
            ? months[^1].HadMovements || remaining != 0
            : openingBalance != 0 || months.Any(m => m.Share > 0 || m.HadMovements);
    }
}
