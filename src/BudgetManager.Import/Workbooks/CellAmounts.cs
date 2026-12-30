using System.Globalization;
using System.Text.RegularExpressions;

namespace BudgetManager.Import.Workbooks;

/// <summary>
/// The amounts in a spreadsheet cell (#27): a typed number is one amount; a formula that only adds or subtracts numbers
/// (=a+b-c, the way the sheet stores several purchases on one day) gives one amount per term, with its sign; any other
/// formula keeps its saved result as one amount, and says so. Empty cells, blanks and zeros give none; a value that
/// isn't a number (text in a day cell, an error like #N/A, TRUE), or a formula's that wasn't saved, is unreadable.
/// </summary>
/// <param name="Values">The amounts, one per purchase: a cell like =700000+120000 gives two.</param>
/// <param name="KeptWhole">The formula wasn't a plain sum of numbers (e.g. =3*15000): its result was kept as one amount.</param>
/// <param name="Unreadable">The value isn't a number, or wasn't saved: nothing was read from it.</param>
public sealed partial record CellAmounts(IReadOnlyList<decimal> Values, bool KeptWhole, bool Unreadable)
{
    private static readonly CellAmounts None = new([], KeptWhole: false, Unreadable: false);

    private static readonly CellAmounts NotANumber = new([], KeptWhole: false, Unreadable: true);

    // At most 20 digits a term (more could overflow a decimal; any amount that long is refused anyway).
    [GeneratedRegex(@"^\s*[+-]?\s*[0-9]{1,20}(\.[0-9]{1,20})?(\s*[+-]\s*[0-9]{1,20}(\.[0-9]{1,20})?)*\s*$")]
    private static partial Regex PlainSum();

    [GeneratedRegex(@"[+-]?\s*[0-9]+(\.[0-9]+)?")]
    private static partial Regex Term();

    [GeneratedRegex(@"\s")]
    private static partial Regex Space();

    /// <summary>Whether a formula only adds or subtracts numbers (=a+b-c): each term is then one amount.</summary>
    public static bool IsPlainSum(string formula) => PlainSum().IsMatch(formula);

    public static CellAmounts Of(Cell? cell)
    {
        if (cell is { Kind: CellKind.Number, Formula: { } formula } && IsPlainSum(formula))
        {
            return new CellAmounts([.. Term().Matches(formula).Select(m => decimal.Parse(Space().Replace(m.Value, ""), NumberStyles.Float, CultureInfo.InvariantCulture)).Where(v => v != 0)], KeptWhole: false, Unreadable: false);
        }

        if (string.IsNullOrWhiteSpace(cell?.Value))
        {
            return cell is { IsUnsaved: true } ? NotANumber : None;
        }

        return cell.Kind == CellKind.Number && decimal.TryParse(cell.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            ? new CellAmounts(value == 0 ? [] : [value], KeptWhole: cell.Formula is not null, Unreadable: false)
            : NotANumber;
    }

    /// <summary>A cell's saved value as one amount, whatever its formula: 0 when empty, null when it isn't a number or wasn't saved.</summary>
    public static decimal? Value(Cell? cell)
    {
        if (cell is { IsUnsaved: true })
        {
            return null;
        }

        var read = Of(cell is null ? null : cell with { Formula = null });
        return read.Unreadable ? null : read.Values.SingleOrDefault();
    }
}
