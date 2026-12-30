namespace BudgetManager.Ui.Wealth;

/// <summary>The look of a line on a <c>LineChart</c> (budget.css): the main figure, solid with the area under it, or one to compare it with, dashed.</summary>
public enum LineLook
{
    Main,
    Reference,
}

/// <summary>
/// A line on a <c>LineChart</c> of <typeparamref name="TPoint"/>s: its name (the legend's, with two lines or more), its
/// value at each point, and its look.
/// </summary>
public sealed record LineSeries<TPoint>(string Name, Func<TPoint, decimal> Value, LineLook Look = LineLook.Main);
