using BudgetManager.Ui.Shell;

namespace BudgetManager.Ui.Budgeting;

/// <summary>How «Resumen»'s year reads where its sections share wording (D34, #153).</summary>
internal static class YearTexts
{
    /// <summary>The closed months, as a sentence starts them: "Noviembre" or "De enero a noviembre" (there is one at least).</summary>
    public static string ClosedMonths(YearView figures) =>
        figures.Closed.Count == 1
            ? Formats.MonthName(figures.Month(figures.Closed[0]))
            : $"De {Formats.MonthNameInText(figures.Month(figures.Closed[0]))} a {Formats.MonthNameInText(figures.Month(figures.Closed[^1]))}";
}
