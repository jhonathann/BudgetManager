using BudgetManager.Domain.Refusals;
using BudgetManager.Import.Workbooks;

namespace BudgetManager.Import.Reading;

/// <summary>
/// One month tab's layout (#27, D30): the header row ("CATEGORÍA" in column A), the tree in columns A–C below it (a
/// category or concept is written on its first row only; a new category starts with no concept) down to the TOTAL row,
/// and the day columns, from E up to the header's "TOTAL" column, the day by position (E is the 1st: the headers'
/// dates are a template's and stale). Names are kept as the app keeps them (spaces folded into one, its rules
/// applied); a category, concept or rubro listed twice (as the app compares names, <see cref="TreeNames"/>) is an error.
/// </summary>
public sealed class MonthTab
{
    public const string NoHeader = "No header row (\"CATEGORÍA\" in column A, \"TOTAL\" after the days).";

    private static readonly int FirstDay = ColumnLetters.Number("E");

    private readonly int _total;

    private MonthTab(IReadOnlyList<Place> places, int total) => (Places, _total) = (places, total);

    /// <summary>A rubro, where it sits in the tree, and its row.</summary>
    public sealed record Place(string Category, string Concept, string Rubro, int Row);

    /// <summary>The tree, in the tab's order.</summary>
    public IReadOnlyList<Place> Places { get; }

    /// <summary>Whether a column holds a day's amounts.</summary>
    public bool IsDay(string column) => ColumnLetters.Number(column) >= FirstDay && ColumnLetters.Number(column) < _total;

    /// <summary>The day of a day column (E is the 1st).</summary>
    public static int Day(string column) => ColumnLetters.Number(column) - FirstDay + 1;

    /// <summary>The tab's layout, with what was noticed in <paramref name="findings"/>; null when it has no header row.</summary>
    public static MonthTab? Read(Sheet tab, List<Finding> findings)
    {
        ArgumentNullException.ThrowIfNull(tab);
        ArgumentNullException.ThrowIfNull(findings);
        var header = Labels.Row(tab, "A", "CATEGORÍA");
        var total = header == 0 ? null : tab.Columns(header).FirstOrDefault(c => Labels.Same(tab.Text(c, header), "TOTAL"));
        if (total is null)
        {
            return null; // the caller says where (NoHeader)
        }

        var places = new List<Place>();
        var categories = new HashSet<string>(TreeNames.Comparer);
        var concepts = new HashSet<string>(TreeNames.Comparer);
        string? category = null, concept = null;
        foreach (var row in tab.Rows.Where(r => r > header))
        {
            if (Labels.Same(tab.Text("B", row), "TOTAL"))
            {
                break;
            }

            if (Name(tab, "A", row, findings) is { } newCategory)
            {
                Twice(categories, newCategory, $"{tab.Name}!A{row}", "category", findings);
                (category, concept) = (newCategory, null);
                concepts.Clear();
            }

            if (Name(tab, "B", row, findings) is { } newConcept)
            {
                Twice(concepts, newConcept, $"{tab.Name}!B{row}", $"concept in {category}", findings);
                concept = newConcept;
            }

            if (Name(tab, "C", row, findings) is not { } rubro)
            {
                continue;
            }

            if (category is null || concept is null)
            {
                findings.Add(new Finding(true, $"{tab.Name}!C{row}", "A rubro with no category or concept above it."));
                continue;
            }

            if (places.Exists(p => TreeNames.Comparer.Equals(p.Category, category) && TreeNames.Comparer.Equals(p.Concept, concept) && TreeNames.Comparer.Equals(p.Rubro, rubro)))
            {
                findings.Add(new Finding(true, $"{tab.Name}!C{row}", $"\"{rubro}\" is listed twice under {category} › {concept}."));
                continue;
            }

            places.Add(new Place(category, concept, rubro, row));
        }

        return new MonthTab(places, ColumnLetters.Number(total));
    }

    private static void Twice(HashSet<string> seen, string name, string where, string what, List<Finding> findings)
    {
        if (!seen.Add(name))
        {
            findings.Add(new Finding(true, where, $"\"{name}\" is listed twice as a {what}."));
        }
    }

    /// <summary>A name as the app keeps it: spaces and line breaks folded into one space; a refused one is an error.</summary>
    private static string? Name(Sheet tab, string column, int row, List<Finding> findings)
    {
        if (tab.Text(column, row) is not { Length: > 0 } text)
        {
            return null;
        }

        var name = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (name != text)
        {
            findings.Add(new Finding(false, $"{tab.Name}!{column}{row}", $"\"{name}\": extra spaces or line breaks folded into one space."));
        }

        try
        {
            return Names.Valid(name, "name", "name");
        }
        catch (InvalidValueException refused)
        {
            findings.Add(new Finding(true, $"{tab.Name}!{column}{row}", $"\"{name}\": {refused.Message}"));
            return null;
        }
    }
}
