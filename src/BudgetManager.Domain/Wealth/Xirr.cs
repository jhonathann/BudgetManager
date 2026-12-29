namespace BudgetManager.Domain.Wealth;

/// <summary>
/// The money-weighted yearly rate of dated flows (D35), as a spreadsheet's XIRR: the rate r at which
/// Σ amount × (1 + r)^(−days / 365) is nothing, days counted from the first flow.
/// </summary>
internal static class Xirr
{
    // Searched between −99.99% and 1,000,000% a year by bisection, which finds a rate there whenever the sum's sign
    // differs at the two ends. It stops at Precision, or once the middle can't move (near the top, two neighbouring
    // doubles are further apart than Precision): halving always gets there, so it always ends (the user's choice).
    private const double Lowest = -0.9999;
    private const double Highest = 10_000d;
    private const double Precision = 1e-12;

    /// <summary>
    /// The rate, to six decimals; −100% when money went in and nothing came back; null when nothing went in, or there is
    /// no single rate between the bounds (the sum's sign is the same at both ends: none, or two, the user's choice).
    /// A day's flows count together, so one put in and taken out the same day cancel.
    /// </summary>
    public static decimal? Of(IReadOnlyList<(DateOnly On, decimal Amount)> flows)
    {
        var days = flows.GroupBy(f => f.On).Select(g => (On: g.Key, Amount: g.Sum(f => f.Amount))).ToList(); // a day of nothing adds nothing
        if (!days.Any(f => f.Amount < 0m))
        {
            return null;
        }

        if (!days.Any(f => f.Amount > 0m))
        {
            return -1m;
        }

        var start = days.Min(f => f.On).DayNumber;
        var points = days.Select(f => ((f.On.DayNumber - start) / 365d, (double)f.Amount)).ToList();
        double Sum(double rate) => points.Sum(p => p.Item2 * Math.Pow(1d + rate, -p.Item1));

        var (low, high) = (Lowest, Highest);
        var (atLow, atHigh) = (Sum(low), Sum(high));
        if (double.IsNaN(atLow) || double.IsNaN(atHigh) || Math.Sign(atLow) == Math.Sign(atHigh))
        {
            return null;
        }

        while (high - low > Precision)
        {
            var middle = (low + high) / 2d;
            if (middle == low || middle == high)
            {
                break;
            }

            if (Math.Sign(Sum(middle)) == Math.Sign(atLow))
            {
                low = middle;
            }
            else
            {
                high = middle;
            }
        }

        return Math.Round((decimal)((low + high) / 2d), 6);
    }
}
