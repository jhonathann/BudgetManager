using System.Globalization;

namespace BudgetManager.Ui.Shell;

/// <summary>
/// The composition bar and meters (#91, budget.css's .composition-bar and .meter: where a category's spending went, each
/// person's income, a budget's shares): how wide each part is drawn.
/// </summary>
public static class CompositionBar
{
    /// <summary>The smallest share a segment is drawn at, in %, so a small one still shows.</summary>
    public static readonly decimal Smallest = 0.8m;

    /// <summary>A segment's width, as a flex weight: its share of the whole, at least <see cref="Smallest"/> %.</summary>
    public static string Weight(decimal amount, decimal whole) =>
        Math.Max(amount / whole * 100, Smallest).ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>A segment's style: its colour (a checked --swatch style; none: the plain colour) and its width.</summary>
    public static string Segment(string? swatch, decimal amount, decimal whole) =>
        string.Join("; ", new[] { swatch, $"flex-grow: {Weight(amount, whole)}" }.OfType<string>());

    /// <summary>A meter's fill style: its width, a share from 0 to 1 (more shows full), and its colour (a checked --swatch style; none: the meter's own).</summary>
    public static string Meter(string? swatch, decimal share) =>
        string.Join("; ", new[] { $"width: {Percent(Math.Clamp(share, 0, 1))}", swatch }.OfType<string>());

    /// <summary>A share from 0 to 1 as CSS reads a length in %: "37.5%" (a dot, whatever the screens' culture).</summary>
    public static string Percent(decimal share) => (share * 100).ToString("0.##", CultureInfo.InvariantCulture) + "%";
}
