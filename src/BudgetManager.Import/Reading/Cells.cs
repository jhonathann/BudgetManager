using System.Globalization;
using BudgetManager.Import.Workbooks;

namespace BudgetManager.Import.Reading;

/// <summary>Reading one cell's number for the tab readers, to the cent as the app keeps it, and writing amounts the same way in every message.</summary>
public static class Cells
{
    public const string NotANumber = "Not a number (text, an error like #N/A, or TRUE/FALSE).";

    /// <summary>A cell's number (0 when empty); null, and an error at <paramref name="where"/>, when it isn't one.</summary>
    public static decimal? Number(Cell? cell, string where, List<Finding> findings)
    {
        ArgumentNullException.ThrowIfNull(findings);
        if (cell is { Kind: CellKind.Number, Formula: not null } && string.IsNullOrWhiteSpace(cell.Value))
        {
            findings.Add(new Finding(true, where, "A formula whose result wasn't saved: open the workbook, let it calculate, and export it again."));
            return null;
        }

        var value = CellAmounts.Value(cell);
        if (value is null)
        {
            findings.Add(new Finding(true, where, NotANumber));
        }

        return value;
    }

    /// <summary>An amount in the report's one format, e.g. "1,234,567.5" (the report is in English, D30).</summary>
    public static string Amount(decimal amount) => amount.ToString("#,##0.####", CultureInfo.InvariantCulture);

    /// <summary>An amount to the cent, as the app rounds money (half a cent up).</summary>
    public static decimal ToCents(decimal amount) => decimal.Round(amount, 2, MidpointRounding.AwayFromZero);

    /// <summary>An amount to the cent (<see cref="ToCents"/>), noted when that changes it.</summary>
    public static decimal Cents(decimal amount, string where, List<Finding> findings)
    {
        ArgumentNullException.ThrowIfNull(findings);
        var cents = ToCents(amount);
        if (cents != amount)
        {
            findings.Add(new Finding(false, where, $"Rounded to the cent: {Amount(cents)}."));
        }

        return cents;
    }
}
