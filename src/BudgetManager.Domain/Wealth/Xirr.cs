namespace BudgetManager.Domain.Wealth;

/// <summary>
/// The money-weighted yearly rate of dated flows (D35), as a spreadsheet's XIRR: the rate r at which
/// Σ amount × (1 + r)^(−days / 365) is nothing, days counted from the first flow.
/// </summary>
internal static class Xirr
{
    // Searched between −99.99% and 1,000,000% a year: bisection always finds a rate there when the sum changes sign.
    private const double Lowest = -0.9999;
    private const double Highest = 10_000d;
    private const double Precision = 1e-12;

    /// <summary>
    /// The rate, to six decimals; −100% when money went in and nothing came back; null when there is no rate to find
    /// (nothing went in, or the sum doesn't change sign between the bounds).
    /// </summary>
    public static decimal? Of(IReadOnlyList<(DateOnly On, decimal Amount)> flows)
    {
        if (!flows.Any(f => f.Amount < 0m))
        {
            return null;
        }

        if (!flows.Any(f => f.Amount > 0m))
        {
            return -1m;
        }

        var start = flows.Min(f => f.On).DayNumber;
        var points = flows.Select(f => ((f.On.DayNumber - start) / 365d, (double)f.Amount)).ToList();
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
