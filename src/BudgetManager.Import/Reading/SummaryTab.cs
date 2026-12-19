using BudgetManager.Import.Workbooks;

namespace BudgetManager.Import.Reading;

/// <summary>
/// What the summary tab (PPTO. MES) says (#27): each category's opening balance ("Saldos Finales Año Anterior",
/// column B), which goes into the import; and, to check the reading against, what each category spent each month
/// ("TOTAL DE GASTOS REAL") and its difference between target and spent, carried month to month ("DIFERENCIA VALOR
/// REAL VS OBJETIVO"). All are the formulas' saved results; months are found by name.
/// </summary>
public sealed record SummaryTab(
    IReadOnlyDictionary<string, decimal> OpeningBalances,
    IReadOnlyDictionary<(string Category, DateOnly Month), decimal> Spent,
    IReadOnlyDictionary<(string Category, DateOnly Month), decimal> Difference)
{
    public static readonly SummaryTab Empty = new(new Dictionary<string, decimal>(), new Dictionary<(string, DateOnly), decimal>(), new Dictionary<(string, DateOnly), decimal>());

    public static SummaryTab Read(Sheet tab, IReadOnlyList<DateOnly> months, IReadOnlyList<string> categories, List<Finding> findings)
    {
        ArgumentNullException.ThrowIfNull(tab);
        ArgumentNullException.ThrowIfNull(months);
        ArgumentNullException.ThrowIfNull(findings);
        var openingHeader = Labels.Row(tab, "B", "Saldos Finales Año Anterior");
        var opening = openingHeader == 0 ? [] : Labels.CategoryRows(tab, openingHeader, categories, findings);
        if (opening.Count == 0)
        {
            findings.Add(new Finding(true, tab.Name, "No opening balances (\"Saldos Finales Año Anterior\" in column B)."));
        }

        return new SummaryTab(
            new Dictionary<string, decimal>(
                opening.Select(o => KeyValuePair.Create(o.Category, BudgetWorkbook.Number(tab["B", o.Row], $"{tab.Name}!B{o.Row}", findings) ?? 0)),
                TreeNames.Comparer),
            Block(tab, "TOTAL DE GASTOS REAL", months, categories, findings),
            Block(tab, "DIFERENCIA VALOR REAL VS OBJETIVO", months, categories, findings));
    }

    private static Dictionary<(string, DateOnly), decimal> Block(Sheet tab, string title, IReadOnlyList<DateOnly> months, IReadOnlyList<string> categories, List<Finding> findings)
    {
        var titleRow = Labels.Row(tab, "C", title);
        var header = titleRow == 0 ? 0 : tab.Rows.FirstOrDefault(r => r > titleRow);
        var columns = header == 0 ? [] : Labels.MonthColumns(tab, header);
        var rows = header == 0 ? [] : Labels.CategoryRows(tab, header, categories, findings);
        if (rows.Count == 0 || !months.All(m => columns.ContainsKey(m.Month)))
        {
            findings.Add(new Finding(true, tab.Name, $"No \"{title}\" table (a row of month names, then a row per category)."));
            return [];
        }

        return (from month in months
                from row in rows
                let column = columns[month.Month]
                select (Key: (row.Category, month), Value: BudgetWorkbook.Number(tab[column, row.Row], $"{tab.Name}!{column}{row.Row}", findings) ?? 0))
            .ToDictionary(x => x.Key, x => x.Value);
    }
}
