namespace BudgetManager.Domain.Budgeting;

/// <summary>
/// Which months the budget covers and which categories a month lists (D14, #26), for the monthly view:
/// <list type="bullet">
/// <item>The budget starts at the first month with saved shares (<see cref="Start"/>): each category starts it with
/// its opening balance, and the carry-over runs month by month from there (<see cref="Series"/>). Months before it
/// carry nothing.</item>
/// <item>A month lists the categories that existed in it, or had a share or movements there; an archived category
/// only while it has a balance or had movements (<see cref="Listed"/>).</item>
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
    /// Whether a month lists a category: one with movements in it always; otherwise one that existed by then (or has
    /// a share there), and, when archived, still has a balance (data-model.md, decision 8). Hiding a category doesn't
    /// change what it carries.
    /// </summary>
    /// <param name="month">The month (its first day).</param>
    /// <param name="createdIn">The month the category was created in (its first day).</param>
    /// <param name="archived">Whether the category is archived.</param>
    /// <param name="share">Its share in force that month.</param>
    /// <param name="remaining">What it has left at the end of the month.</param>
    /// <param name="hadMovements">Whether any movement in the month is under it.</param>
    public static bool Listed(DateOnly month, DateOnly createdIn, bool archived, decimal share, decimal remaining, bool hadMovements) =>
        hadMovements || ((month >= createdIn || share > 0) && (!archived || remaining != 0));
}
