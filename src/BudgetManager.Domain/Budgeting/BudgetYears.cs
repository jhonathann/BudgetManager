namespace BudgetManager.Domain.Budgeting;

/// <summary>A year of the budget, for «Resumen»'s year view (D34, #153).</summary>
public static class BudgetYears
{
    /// <summary>
    /// Whether the year lists a category: one with a share in force or movements in any of its months, archived or
    /// not. One that only carried a balance through the year planned and spent nothing in it.
    /// </summary>
    /// <param name="months">Each month of the year: the category's share in force, and whether it had movements.</param>
    public static bool Listed(IEnumerable<(decimal Share, bool HadMovements)> months)
    {
        ArgumentNullException.ThrowIfNull(months);
        return months.Any(m => m.Share > 0 || m.HadMovements);
    }
}
