namespace Teddy.Domain.Wealth;

/// <summary>
/// The volatility (#227, D35): how much accounts go up and down, as the standard deviation of their changes from a month
/// to the next, without the contributions, as a yearly figure. Records aren't a month apart to the day, so each change
/// counts for the days it took; for monthly records it is about the changes' standard deviation × √12. A change is a share
/// of the value the record before left, as the records' «Cambio»: a contribution far larger than that, noted after it had
/// earned something, reads as a jump (accepted, the user's choice).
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
    /// <paramref name="onlyLastYear"/>; null without a year of money in them (at its start, for the last year: as the
    /// XIRR's), with too few changes, or past <see cref="Highest"/>.
    /// </summary>
    public static decimal? Of(IReadOnlyList<List<AccountRecord>> histories, bool onlyLastYear)
    {
        var points = Points(histories);
        var byYearBefore = points.Where(p => p.On <= points[^1].On.AddMonths(-12)).ToList();
        if (!(onlyLastYear ? byYearBefore.TakeLast(1) : byYearBefore).Any(p => p.Value > 0m))
        {
            return null;
        }

        var apart = Apart(points);
        var start = onlyLastYear ? Math.Max(0, apart.FindLastIndex(p => p.On <= byYearBefore[^1].On)) : 0; // the first, when that day's counts with a later one
        var changes = Changes(apart[start..]);
        return changes.Count >= FewestChanges && Yearly(changes) is var volatility and <= Highest ? Math.Round((decimal)volatility, 6) : null;
    }

    // A day with records: what the money there was became with them (1.01 = 1% up), and what there is after them.
    private readonly record struct Point(DateOnly On, double Growth, decimal Value);

    private static List<Point> Points(IReadOnlyList<List<AccountRecord>> histories)
    {
        var points = new List<Point>();
        var values = new decimal[histories.Count];
        var total = 0m;
        var records = histories.SelectMany((h, account) => h.Select((r, i) => (r.On, Account: account, r.ValueAfter, PutIn: Returns.PutIn(h, i))));
        foreach (var day in records.GroupBy(r => r.On).OrderBy(d => d.Key))
        {
            var (before, gain) = (total, 0m);
            foreach (var record in day)
            {
                var moved = record.ValueAfter - values[record.Account];
                gain += moved - record.PutIn;
                total += moved;
                values[record.Account] = record.ValueAfter;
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
