namespace BudgetManager.Domain.Budgeting;

/// <summary>A year of the budget, for «Resumen»'s year view (D34, #153).</summary>
public static class BudgetYears
{
    /// <summary>
    /// Whether the year lists a category: one with a share in force in any of its months, or with movements in it,
    /// archived or not. One that only carried a balance through the year planned and spent nothing in it.
    /// </summary>
    /// <param name="shares">The category's share in force each month of the year.</param>
    /// <param name="hadMovements">Whether it had movements in the year.</param>
    public static bool Listed(IEnumerable<decimal> shares, bool hadMovements)
    {
        ArgumentNullException.ThrowIfNull(shares);
        return hadMovements || shares.Any(s => s > 0);
    }
}
