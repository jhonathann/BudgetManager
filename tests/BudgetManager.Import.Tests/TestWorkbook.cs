using System.Globalization;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace BudgetManager.Import.Tests;

/// <summary>A formula and the result the sheet saved for it.</summary>
internal sealed record Formula(string Text, decimal Result);

/// <summary>
/// A made-up workbook written as a real .xlsx (D12: nothing real is committed), laid out like the family's: cells are
/// text, numbers or formulas (<see cref="Formula"/>); <see cref="Inline"/> writes text as an inline string.
/// </summary>
internal sealed class TestWorkbook
{
    private readonly List<(string Name, Dictionary<(string Column, int Row), object> Cells)> _tabs = [];

    /// <summary>Text written inline rather than as a shared string (some exports do).</summary>
    internal sealed record Inline(string Text);

    /// <summary>A cell with no value (an export writes one for a formatted empty cell).</summary>
    internal sealed record Blank;

    /// <summary>A formula whose result wasn't saved (a tool that doesn't calculate).</summary>
    internal sealed record Unsaved(string Formula);

    /// <summary>An error cell, like #N/A, or a TRUE/FALSE one (<paramref name="Boolean"/>).</summary>
    internal sealed record NotANumber(string Value, bool Boolean = false);

    /// <summary>A text cell pointing at shared text by index, which may not be there (a malformed file).</summary>
    internal sealed record SharedIndex(string Index);

    /// <summary>A cell written without its reference, or with this one (a malformed file).</summary>
    internal sealed record Malformed(string? Reference);

    private readonly List<string> _charts = [];

    /// <summary>A tab that holds only a chart.</summary>
    public void ChartTab(string name) => _charts.Add(name);

    /// <summary>Column letters from a number: 1 is A, 27 AA.</summary>
    public static string Letters(int number)
    {
        var letters = "";
        for (; number > 0; number = (number - 1) / 26)
        {
            letters = (char)('A' + ((number - 1) % 26)) + letters;
        }

        return letters;
    }

    public Dictionary<(string Column, int Row), object> Tab(string name)
    {
        if (_tabs.Find(t => t.Name == name) is { Cells: { } existing })
        {
            return existing;
        }

        var cells = new Dictionary<(string, int), object>();
        _tabs.Add((name, cells));
        return cells;
    }

    public void Remove(string name) => _tabs.RemoveAll(t => t.Name == name);

    public string Save()
    {
        var path = Path.Combine(Path.GetTempPath(), $"budget-{Guid.NewGuid():N}.xlsx");
        using var document = SpreadsheetDocument.Create(path, SpreadsheetDocumentType.Workbook);
        var workbook = document.AddWorkbookPart();
        workbook.Workbook = new Workbook();
        var shared = new List<string>();
        var sheets = workbook.Workbook.AppendChild(new Sheets());
        uint id = 1;
        foreach (var (name, cells) in _tabs)
        {
            var part = workbook.AddNewPart<WorksheetPart>();
            var data = new SheetData();
            foreach (var row in cells.GroupBy(c => c.Key.Row).OrderBy(g => g.Key))
            {
                var line = new Row { RowIndex = (uint)row.Key };
                foreach (var ((column, _), value) in row.OrderBy(c => Workbooks.ColumnLetters.Number(c.Key.Column)))
                {
                    line.Append(Cell($"{column}{row.Key}", value, shared));
                }

                data.Append(line);
            }

            part.Worksheet = new Worksheet(data);
            sheets.Append(new Sheet { Id = workbook.GetIdOfPart(part), SheetId = id++, Name = name });
        }

        foreach (var name in _charts)
        {
            var chart = workbook.AddNewPart<ChartsheetPart>();
            chart.Chartsheet = new Chartsheet(new ChartSheetViews(new ChartSheetView { WorkbookViewId = 0 }), new Drawing { Id = "rIdMissing" });
            sheets.Append(new Sheet { Id = workbook.GetIdOfPart(chart), SheetId = id++, Name = name });
        }

        if (shared.Count > 0)
        {
            var strings = workbook.AddNewPart<SharedStringTablePart>();
            strings.SharedStringTable = new SharedStringTable([.. shared.Select(text => new SharedStringItem(new Text(text)))]);
        }

        return path;
    }

    private static Cell Cell(string reference, object value, List<string> shared) => value switch
    {
        string text => new Cell { CellReference = reference, DataType = CellValues.SharedString, CellValue = new CellValue(Index(shared, text)) },
        Unsaved unsaved => new Cell { CellReference = reference, CellFormula = new CellFormula(unsaved.Formula) },
        Blank => new Cell { CellReference = reference },
        SharedIndex index => new Cell { CellReference = reference, DataType = CellValues.SharedString, CellValue = new CellValue(index.Index) },
        Malformed malformed => new Cell { CellReference = malformed.Reference, CellValue = new CellValue("1") },
        NotANumber bad => new Cell { CellReference = reference, DataType = bad.Boolean ? CellValues.Boolean : CellValues.Error, CellValue = new CellValue(bad.Value) },
        Inline inline => new Cell { CellReference = reference, DataType = CellValues.InlineString, InlineString = new InlineString(new Text(inline.Text)) },
        Formula formula => new Cell { CellReference = reference, CellFormula = new CellFormula(formula.Text), CellValue = new CellValue(Number(formula.Result)) },
        _ => new Cell { CellReference = reference, CellValue = new CellValue(Number(Convert.ToDecimal(value, CultureInfo.InvariantCulture))) },
    };

    private static string Number(decimal value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Index(List<string> shared, string text)
    {
        var index = shared.IndexOf(text);
        if (index < 0)
        {
            shared.Add(text);
            index = shared.Count - 1;
        }

        return index.ToString(CultureInfo.InvariantCulture);
    }
}
