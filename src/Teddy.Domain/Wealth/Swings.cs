namespace Teddy.Domain.Wealth;

/// <summary>
/// The volatility (#227, D35): how much accounts go up and down, as the standard deviation of their changes from a month
/// to the next, without the contributions, as a yearly figure. Records aren't a month apart to the day, so each change
/// counts for the days it took; exactly a month apart, it is the changes' standard deviation × √12.
/// </summary>
internal static class Swings
{
    /// <summary>
    /// The fewest days a change is taken over: records nearer than that count as one (a contribution noted days after the
    /// balances, accounts noted on different days), as a few days' change says nothing of a month's.
    /// </summary>
    public const int FewestDays = 20;

    /// <summary>The fewest changes it is worked out from: two of every three months of a year.</summary>
    public const int FewestChanges = 8;

    // Past this, a figure says nothing (an account of a few pesos that took in millions as a value, not a contribution).
    private const double Highest = 10_000d;

    /// <summary>
    /// The volatility of the accounts together (each one's records by date), to six decimals, from their first record, or
    /// <paramref name="onlyLastYear"/>; null when they don't go back to <paramref name="yearBefore"/>, or with too few changes.
    /// </summary>
    public static decimal? Of(IReadOnlyList<List<AccountRecord>> histories, DateOnly yearBefore, bool onlyLastYear)
    {
        var points = Apart(Points(histories));
        var start = points.FindLastIndex(p => p.On <= yearBefore);
        if (start < 0)
        {
            return null;
        }

        var changes = Changes(onlyLastYear ? points[start..] : points);
        return changes.Count >= FewestChanges && Yearly(changes) is var volatility and <= Highest ? Math.Round((decimal)volatility, 6) : null;
    }

    // A day with records: what the money there was became with them (1.01 = 1% up; an account's first record brings its
    // money in, it earns nothing), and what there is after them.
    private readonly record struct Point(DateOnly On, double Growth, decimal Value);

    private static List<Point> Points(IReadOnlyList<List<AccountRecord>> histories)
    {
        var points = new List<Point>();
        var values = new decimal?[histories.Count];
        var total = 0m;
        foreach (var day in histories.SelectMany((h, i) => h.Select(r => (Account: i, Record: r))).GroupBy(r => r.Record.On).OrderBy(d => d.Key))
        {
            var before = total;
            var gain = 0m;
            foreach (var (account, record) in day)
            {
                gain += record.ValueBefore - (values[account] ?? record.ValueBefore);
                total += record.ValueAfter - (values[account] ?? 0m);
                values[account] = record.ValueAfter;
            }

            points.Add(new Point(day.Key, before > 0m ? 1d + (double)(gain / before) : 1d, total));
        }

        return points;
    }

    // The days at least FewestDays apart, from the latest back; one left out adds its growth to the next one's.
    private static List<Point> Apart(List<Point> points)
    {
        var apart = new List<Point>();
        foreach (var point in Enumerable.Reverse(points))
        {
            if (apart.Count == 0 || apart[^1].On.DayNumber - point.On.DayNumber >= FewestDays)
            {
                apart.Add(point);
            }
            else
            {
                apart[^1] = apart[^1] with { Growth = apart[^1].Growth * point.Growth };
            }
        }

        apart.Reverse();
        return apart;
    }

    // From each day to the next, the years between them and the change, only while there was money.
    private static List<(double Years, double Change)> Changes(List<Point> points) =>
        [.. points.Zip(points.Skip(1)).Where(p => p.First.Value > 0m).Select(p => ((p.Second.On.DayNumber - p.First.On.DayNumber) / 365d, p.Second.Growth - 1d))];

    // The standard deviation of the changes around what the same days would bring at the average pace, a year's worth.
    private static double Yearly(List<(double Years, double Change)> changes)
    {
        var pace = changes.Sum(c => c.Change) / changes.Sum(c => c.Years);
        return Math.Sqrt(changes.Sum(c => Math.Pow(c.Change - (pace * c.Years), 2d) / c.Years) / (changes.Count - 1));
    }
}
