namespace BudgetManager.Ui.Wealth;

/// <summary>
/// A chart's Y axis (D35, #203): from <see cref="Low"/> to <see cref="High"/>, round figures around the values drawn
/// (never stretched to zero: the user's choice), with a line at each of <see cref="Ticks"/>, lowest first. At most six
/// ticks, 1, 2 or 5 times a power of ten apart, usually three or more; two when the values are closer than the labels can
/// tell apart, and one when they are all the same.
/// </summary>
public sealed record AxisScale(IReadOnlyList<decimal> Ticks)
{
    public decimal Low => Ticks[0];

    public decimal High => Ticks[^1];

    /// <summary>The scale around values from <paramref name="low"/> to <paramref name="high"/>.</summary>
    public static AxisScale Around(decimal low, decimal high)
    {
        if (low == high)
        {
            return new([low]);
        }

        // No finer than its labels tell apart: a peso, or from a million up a thousand (Formats.AxisMoney's three decimals).
        var unit = Math.Max(Math.Abs(low), Math.Abs(high)) >= 1_000_000m ? 1_000m : 1m;
        var rough = (high - low) / 4m;
        while (unit * 10m <= rough)
        {
            unit *= 10m;
        }

        var step = unit * (rough <= unit ? 1m : rough <= 2m * unit ? 2m : rough <= 5m * unit ? 5m : 10m);
        var first = Math.Floor(low / step);
        var last = Math.Ceiling(high / step);
        return new([.. Enumerable.Range(0, (int)(last - first) + 1).Select(i => (first + i) * step)]);
    }

    /// <summary>Where a value sits, 0 at the bottom and 1 at the top; in the middle when every value is the same.</summary>
    public double At(decimal value) => High == Low ? 0.5 : (double)((value - Low) / (High - Low));
}
