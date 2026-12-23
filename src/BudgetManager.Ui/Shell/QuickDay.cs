namespace BudgetManager.Ui.Shell;

/// <summary>A day a tap picks in <see cref="DayChoice"/>: how its chip reads («Hoy») and the day.</summary>
public sealed record QuickDay(string Label, DateOnly Day);
