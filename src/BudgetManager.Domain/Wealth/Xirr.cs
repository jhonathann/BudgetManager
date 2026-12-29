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
    /// The rate of a day's flows each (some money in, from <see cref="Returns"/>), to six decimals; −100% when nothing
    /// came back; null when there is no single rate between the bounds (the sum's sign is the same at both ends: none,
    /// or two, the user's choice). A day of nothing adds nothing.
    /// </summary>
    public static decimal? Of(IReadOnlyList<(DateOnly On, decimal Amount)> days)
    {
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
