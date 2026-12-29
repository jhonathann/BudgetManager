namespace BudgetManager.Domain.Wealth;

/// <summary>
/// The months «Patrimonio»'s charts look over (#179, #180, the user's choice): «Resumen»'s net worth and the change under
/// it, and «Inversiones»' value against what was put in.
/// </summary>
public enum WealthPeriod
{
    /// <summary>The last 12 months, ending this month (the screen opens on it).</summary>
    TwelveMonths,

    /// <summary>This calendar year, from January; its change counts from last December's end.</summary>
    ThisYear,

    /// <summary>Every month since the first record.</summary>
    All,
}

/// <summary>Which months a <see cref="WealthPeriod"/> covers.</summary>
public static class WealthPeriods
{
    /// <summary>
    /// The month a period is compared with, its chart showing the months after it: 12 months before this month, or last
    /// December; none for the whole history.
    /// </summary>
    public static DateOnly? ComparedWith(DateOnly thisMonth, WealthPeriod period) => period switch
    {
        WealthPeriod.TwelveMonths => thisMonth.AddMonths(-12),
        WealthPeriod.ThisYear => new DateOnly(thisMonth.Year - 1, 12, 1),
        _ => null,
    };

    /// <summary>The months a period charts, from months oldest first with this month (the family's) last.</summary>
    public static IReadOnlyList<T> Charted<T>(IReadOnlyList<T> months, Func<T, DateOnly> month, WealthPeriod period)
    {
        ArgumentNullException.ThrowIfNull(months);
        ArgumentNullException.ThrowIfNull(month);
        if (months.Count == 0)
        {
            return [];
        }

        return ComparedWith(month(months[^1]), period) is { } start ? [.. months.Where(m => month(m) > start)] : months;
    }
}
