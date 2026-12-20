using System.Globalization;
using System.Text;
using BudgetManager.Import.Workbooks;

namespace BudgetManager.Import.Reading;

/// <summary>
/// Finding the sheet's own labels and tables (#27): headers, "TOTAL", month names and the summary tabs' per-category
/// tables. Labels match ignoring case, accents and spaces around them; the tree's names follow the app's rule
/// instead (<see cref="TreeNames"/>).
/// </summary>
public static class Labels
{
    private static readonly string[] MonthNames =
        ["enero", "febrero", "marzo", "abril", "mayo", "junio", "julio", "agosto", "septiembre", "octubre", "noviembre", "diciembre"];

    /// <summary>Two labels are the same ignoring case, accents and spaces around them.</summary>
    public static bool Same(string? a, string? b) => a is not null && b is not null && Key(a) == Key(b);

    /// <summary>A month's name in Spanish (1 is "enero").</summary>
    public static string MonthName(int month) => MonthNames[month - 1];

    /// <summary>The first row whose cell in <paramref name="column"/> is this label; 0 when none.</summary>
    public static int Row(Sheet tab, string column, string label) => tab.Rows.FirstOrDefault(r => Same(tab.Text(column, r), label));

    /// <summary>Each month's column, by its name in <paramref name="headerRow"/>.</summary>
    public static Dictionary<int, string> MonthColumns(Sheet tab, int headerRow) =>
        tab.Columns(headerRow)
            .Select(c => (Column: c, Month: Array.FindIndex(MonthNames, m => Same(tab.Text(c, headerRow), m)) + 1))
            .Where(c => c.Month > 0)
            .GroupBy(c => c.Month).ToDictionary(g => g.Key, g => g.First().Column);

    /// <summary>
    /// The rows of a per-category table below <paramref name="header"/>: one per category, named in column C, in the
    /// tree's order, matched by position (a name that differs is noted: "AHORRO/INVERSIÓN" is "Ahorros").
    /// </summary>
    public static List<(string Category, int Row)> CategoryRows(Sheet tab, int header, IReadOnlyList<string> categories, List<Finding> findings)
    {
        var rows = tab.Rows.Where(r => r > header).Take(categories.Count).ToList();
        if (rows.Count < categories.Count || rows.Any(r => tab.Text("C", r) is null))
        {
            findings.Add(new Finding(true, $"{tab.Name}!C{header + 1}", $"Expected {categories.Count} category rows here, in the tree's order."));
            return [];
        }

        var matched = categories.Zip(rows, (category, row) => (Category: category, Row: row)).ToList();
        foreach (var (category, row) in matched.Where(m => !Same(tab.Text("C", m.Row), m.Category)))
        {
            findings.Add(new Finding(false, $"{tab.Name}!C{row}", $"\"{tab.Text("C", row)}\" read as the category \"{category}\" (same position)."));
        }

        return matched;
    }

    private static string Key(string text) =>
        new string([.. text.Trim().Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)])
            .ToUpperInvariant();
}

/// <summary>
/// How the tree's names compare: as the app's database does (case ignored, accents count; data-model.md), so a name
/// the app would take as a duplicate is one here too, and one it accepts ("Café" next to "Cafe") is accepted.
/// </summary>
public static class TreeNames
{
    public static readonly StringComparer Comparer = StringComparer.InvariantCultureIgnoreCase;
}
