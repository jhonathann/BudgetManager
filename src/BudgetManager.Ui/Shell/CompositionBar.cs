using System.Globalization;

namespace BudgetManager.Ui.Shell;

/// <summary>The composition bar (#91, budget.css's .composition-bar: where a category's spending went, each person's income).</summary>
public static class CompositionBar
{
    /// <summary>The smallest share a segment is drawn at, in %, so a small one still shows.</summary>
    public static readonly decimal Smallest = 0.8m;

    /// <summary>A segment's width, as a flex weight: its share of the whole, at least <see cref="Smallest"/> %.</summary>
    public static string Weight(decimal amount, decimal whole) =>
        Math.Max(amount / whole * 100, Smallest).ToString("0.###", CultureInfo.InvariantCulture);
}
