namespace BudgetManager.Domain.Wealth;

/// <summary>The months «Patrimonio · Resumen» looks over (#179, the user's choice): its chart and the change under net worth.</summary>
public enum NetWorthPeriod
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
/// Net worth's changes over a period: this month's (from last month's end; null with no month before), the period's
/// (now minus at <see cref="ComparedWith"/>'s end; null with nothing before), and the months to chart.
/// <see cref="Shortened"/> is whether <see cref="ComparedWith"/> isn't the month the period asks for (the history is
/// shorter, or the period is the whole history): then the change is "compared with" that month.
/// </summary>
public sealed record NetWorthChanges(decimal? Month, decimal? Period, DateOnly? ComparedWith, bool Shortened, IReadOnlyList<NetWorthPoint> Chart)
{
    /// <summary>
    /// Works them out from net worth at each month's end (<see cref="NetWorth.ByMonth"/>, oldest first, this month last:
    /// the family's, so a device's clock can't put the screen in another month).
    /// </summary>
    public static NetWorthChanges Of(IReadOnlyList<(DateOnly Month, decimal NetWorth)> months, NetWorthPeriod period)
    {
        ArgumentNullException.ThrowIfNull(months);
        if (months.Count == 0)
        {
            return new(null, null, null, false, []);
        }

        var thisMonth = months[^1].Month;
        var points = months.Select((m, i) => new NetWorthPoint(m.Month, m.NetWorth, i == 0 ? null : m.NetWorth - months[i - 1].NetWorth)).ToList();
        var asked = period switch
        {
            NetWorthPeriod.TwelveMonths => thisMonth.AddMonths(-12),
            NetWorthPeriod.ThisYear => new DateOnly(thisMonth.Year - 1, 12, 1),
            _ => (DateOnly?)null,
        };
        var compared = points.FirstOrDefault(p => p.Month == asked) ?? (points.Count > 1 ? points[0] : null);
        return new(
            points[^1].Change,
            compared is null ? null : points[^1].NetWorth - compared.NetWorth,
            compared?.Month,
            compared is not null && compared.Month != asked,
            [.. points.Where(p => asked is not { } start || p.Month > start)]);
    }
}
