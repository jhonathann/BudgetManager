using System.Globalization;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace BudgetManager.Import.Workbooks;

/// <summary>What a cell holds: a number (or nothing), text, or something that isn't a number (an error like #N/A, TRUE).</summary>
public enum CellKind
{
    Number,
    Text,
    NotANumber,
}

/// <summary>A cell as the export saved it: its formula's text (without "="), if any, and its value as text.</summary>
/// <param name="Formula">The formula, e.g. "700000+120000"; null for a typed value.</param>
/// <param name="Value">The value (a formula's saved result), e.g. "820000" or "Gastos"; null when empty.</param>
/// <param name="Kind">What the value is.</param>
public sealed record Cell(string? Formula, string? Value, CellKind Kind)
{
    public bool IsText => Kind == CellKind.Text;

    /// <summary>A formula whose result wasn't saved (a tool that doesn't calculate): it isn't empty, but its value can't be read.</summary>
    public bool IsUnsaved => Kind == CellKind.Number && Formula is not null && string.IsNullOrWhiteSpace(Value);
}

/// <summary>One tab's cells, by column letters and row number (e.g. "E", 5).</summary>
public sealed class Sheet(string name, IReadOnlyDictionary<(string Column, int Row), Cell> cells)
{
    /// <summary>The tab's name, without spaces around it (the family's has one with a leading space).</summary>
    public string Name { get; } = name.Trim();

    public Cell? this[string column, int row] => cells.GetValueOrDefault((column, row));

    /// <summary>The cell's text, trimmed, when it holds text; otherwise null.</summary>
    public string? Text(string column, int row) => this[column, row] is { IsText: true, Value: { } text } ? text.Trim() : null;

    /// <summary>Whether a cell holds nothing; a formula whose result wasn't saved isn't blank (<see cref="Cell.IsUnsaved"/>).</summary>
    public bool IsBlank(string column, int row) =>
        this[column, row] is not { } cell || (string.IsNullOrWhiteSpace(cell.Value) && !cell.IsUnsaved);

    /// <summary>The rows that have any cell, in order.</summary>
    public IEnumerable<int> Rows => cells.Keys.Select(k => k.Row).Distinct().Order();

    /// <summary>The columns used in a row, in order (A, B, …, Z, AA, …).</summary>
    public IEnumerable<string> Columns(int row) => cells.Keys.Where(k => k.Row == row).Select(k => k.Column).OrderBy(ColumnLetters.Number);
}

/// <summary>
/// A workbook's tabs, read once from an .xlsx file. It expects a well-formed export (Google Sheets writes every part and
/// cell reference this reads); a file that isn't one fails to open, with <see cref="InvalidDataException"/> where a
/// cell can't be read. Tabs that hold only a chart are skipped. A part bigger than any sheet of the family's
/// (<see cref="MaxCharactersInPart"/>) is refused, so a crafted file can't fill the memory.
/// </summary>
public sealed class Workbook(IReadOnlyDictionary<string, Sheet> sheets)
{
    public const long MaxCharactersInPart = 50_000_000;

    /// <summary>The tab with this name (ignoring spaces around it), if there is one.</summary>
    public Sheet? this[string name] => sheets.Values.FirstOrDefault(s => s.Name == name);

    /// <summary>Every tab, in no particular order.</summary>
    public IEnumerable<Sheet> Sheets => sheets.Values;

    /// <summary>The workbook at <paramref name="path"/>, or null, saying why on <paramref name="error"/>, when it can't be opened as one.</summary>
    public static Workbook? TryOpen(string path, TextWriter error)
    {
        ArgumentNullException.ThrowIfNull(error);
        try
        {
            return Open(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or FormatException or OpenXmlPackageException)
        {
            error.WriteLine($"Couldn't open the workbook {path}: {e.Message}");
            return null;
        }
    }

    public static Workbook Open(string path)
    {
        using var document = SpreadsheetDocument.Open(path, isEditable: false, new OpenSettings { MaxCharactersInPart = MaxCharactersInPart });
        var part = document.WorkbookPart!;
        var shared = part.SharedStringTablePart?.SharedStringTable!.Elements<SharedStringItem>().Select(i => i.InnerText).ToList() ?? []; // none when no cell has text
        var sheets = new Dictionary<string, Sheet>();
        foreach (var entry in part.Workbook!.Sheets!.Elements<DocumentFormat.OpenXml.Spreadsheet.Sheet>())
        {
            var name = entry.Name!.Value!;
            if (part.GetPartById(entry.Id!.Value!) is not WorksheetPart worksheet)
            {
                continue; // a tab with only a chart
            }

            var data = worksheet.Worksheet!;
            var cells = new Dictionary<(string, int), Cell>();
            foreach (var cell in data.Descendants<DocumentFormat.OpenXml.Spreadsheet.Cell>())
            {
                var type = cell.DataType?.Value;
                var raw = type == CellValues.InlineString ? cell.InlineString!.InnerText : cell.CellValue?.Text;
                var (value, kind) = true switch
                {
                    _ when type == CellValues.SharedString => (Shared(shared, raw), CellKind.Text),
                    _ when type == CellValues.String || type == CellValues.InlineString => (raw, CellKind.Text),
                    _ when type == CellValues.Error || type == CellValues.Boolean => (raw, CellKind.NotANumber),
                    _ => (raw, CellKind.Number),
                };
                cells[ColumnLetters.Split(cell.CellReference)] = new Cell(cell.CellFormula?.Text, value, kind); // none reads as empty: refused
            }

            sheets[name] = new Sheet(name, cells);
        }

        return new Workbook(sheets);
    }

    private static string Shared(List<string> shared, string? index) =>
        int.TryParse(index, NumberStyles.None, CultureInfo.InvariantCulture, out var i) && i < shared.Count
            ? shared[i]
            : throw new InvalidDataException($"A text cell points at shared text {index}, which isn't there.");
}

/// <summary>Column letters: A is 1, Z 26, AA 27.</summary>
public static class ColumnLetters
{
    public static int Number(string column) => column.Aggregate(0, (n, c) => (n * 26) + c - 'A' + 1);

    /// <summary>The last column a sheet can have (XFD).</summary>
    public const int LastColumn = 16_384;

    /// <summary>
    /// A reference like "AB12" as its column and row; anything else (none, no column, a column past XFD, a row too large)
    /// is refused.
    /// </summary>
    public static (string Column, int Row) Split(string? reference)
    {
        reference ??= "";
        var letters = new string([.. reference.TakeWhile(char.IsAsciiLetterUpper)]);
        return int.TryParse(reference[letters.Length..], NumberStyles.None, CultureInfo.InvariantCulture, out var row)
            && letters.Length is > 0 and <= 3 && Number(letters) <= LastColumn
            ? (letters, row)
            : throw new InvalidDataException($"\"{reference}\" isn't a cell reference.");
    }
}
