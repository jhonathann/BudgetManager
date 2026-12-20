using BudgetManager.Domain.Categories;
using BudgetManager.Domain.Refusals;
using BudgetManager.Import.Workbooks;

namespace BudgetManager.Import.Reading;

/// <summary>
/// One month tab's layout (#27, D30): the header row ("CATEGORÍA" in column A), the tree in columns A–C below it (a
/// category or concept is written on its first row only; a new category starts with no concept) down to the TOTAL row,
/// and the day columns, from E up to the header's "TOTAL" column, the day by position (E is the 1st: the headers'
/// dates are a template's and stale). A category or concept with no rubros yet is kept, empty.
/// <para>Names: the reader folds runs of spaces and line breaks into one space (its own rule, noted: the app refuses
/// line breaks and would keep double spaces), then applies the app's rules (<see cref="Names"/>). A category, concept
/// or rubro listed twice, as the app compares names (<see cref="TreeNames"/>), is an error.</para>
/// </summary>
public sealed class MonthTab
{
    public const string NoHeader = "No header row (\"CATEGORÍA\" in column A, \"TOTAL\" after the days).";

    private static readonly int FirstDay = ColumnLetters.Number("E");

    private readonly int _total;

    private MonthTab(IReadOnlyList<Category> tree, IReadOnlyList<Place> places, IReadOnlyList<string> strays, int total) =>
        (Tree, Places, AmountsWithoutRubro, _total) = (tree, places, strays, total);

    /// <summary>A rubro, where it sits in the tree, and its row.</summary>
    public sealed record Place(string Category, string Concept, string Rubro, int Row);

    /// <summary>A category and its concepts, in the tab's order (either may be empty).</summary>
    public sealed record Category(string Name, IReadOnlyList<Concept> Concepts);

    /// <summary>A concept and its rubros' names, in the tab's order.</summary>
    public sealed record Concept(string Name, IReadOnlyList<string> Rubros);

    /// <summary>The whole tree, in the tab's order.</summary>
    public IReadOnlyList<Category> Tree { get; }

    /// <summary>The rubros, with their rows, in the tab's order.</summary>
    public IReadOnlyList<Place> Places { get; }

    /// <summary>Day cells with an amount on a row that has no rubro (e.g. A1 references): nothing to file them under.</summary>
    public IReadOnlyList<string> AmountsWithoutRubro { get; }

    /// <summary>Whether a column holds a day's amounts.</summary>
    public bool IsDay(string column) => ColumnLetters.Number(column) >= FirstDay && ColumnLetters.Number(column) < _total;

    /// <summary>The day of a day column (E is the 1st).</summary>
    public static int Day(string column) => ColumnLetters.Number(column) - FirstDay + 1;

    /// <summary>Whether two tabs list the same tree, names compared as the app does.</summary>
    public bool SameTree(MonthTab other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return Pairs(Tree, other.Tree, (a, b) => Same(a.Name, b.Name) && Pairs(a.Concepts, b.Concepts, SameConcept));
    }

    private static bool SameConcept(Concept a, Concept b) => Same(a.Name, b.Name) && Pairs(a.Rubros, b.Rubros, Same);

    private static bool Pairs<T>(IReadOnlyList<T> a, IReadOnlyList<T> b, Func<T, T, bool> same) =>
        a.Count == b.Count && a.Zip(b).All(p => same(p.First, p.Second));

    /// <summary>The tab's layout, with what was noticed in <paramref name="findings"/>; null when it has no header row.</summary>
    public static MonthTab? Read(Sheet tab, List<Finding> findings)
    {
        ArgumentNullException.ThrowIfNull(tab);
        ArgumentNullException.ThrowIfNull(findings);
        var header = Labels.Row(tab, "A", "CATEGORÍA");
        var total = header == 0 ? null : tab.Columns(header).FirstOrDefault(c => ColumnLetters.Number(c) > FirstDay && Labels.Same(tab.Text(c, header), "TOTAL"));
        if (total is null)
        {
            return null; // the caller says where (NoHeader)
        }

        var tree = new List<(string Name, List<(string Name, List<string> Rubros)> Concepts)>();
        var places = new List<Place>();
        var strays = new List<string>();
        foreach (var row in tab.Rows.Where(r => r > header))
        {
            if (Labels.Same(tab.Text("B", row), "TOTAL"))
            {
                break;
            }

            if (Name(tab, "A", row, findings) is { } category)
            {
                Twice(tree.Select(c => c.Name), category, $"{tab.Name}!A{row}", "category", findings);
                tree.Add((category, []));
            }

            if (Name(tab, "B", row, findings) is { } concept)
            {
                if (tree.Count == 0)
                {
                    findings.Add(new Finding(true, $"{tab.Name}!B{row}", "A concept with no category above it."));
                }
                else
                {
                    Twice(tree[^1].Concepts.Select(n => n.Name), concept, $"{tab.Name}!B{row}", $"concept in {tree[^1].Name}", findings);
                    tree[^1].Concepts.Add((concept, []));
                }
            }

            if (Name(tab, "C", row, findings) is not { } rubro)
            {
                strays.AddRange(tab.Columns(row)
                    .Where(c => ColumnLetters.Number(c) >= FirstDay && ColumnLetters.Number(c) < ColumnLetters.Number(total) && CellAmounts.Of(tab[c, row]) is { Values.Count: > 0 } or { Unreadable: true })
                    .Select(c => $"{tab.Name}!{c}{row}"));
                continue;
            }

            if (tree is not [.., (_, [.., _])])
            {
                findings.Add(new Finding(true, $"{tab.Name}!C{row}", "A rubro with no category or concept above it."));
                continue;
            }

            var (categoryName, concepts) = tree[^1];
            var (conceptName, rubros) = concepts[^1];
            if (rubros.Contains(rubro, TreeNames.Comparer))
            {
                findings.Add(new Finding(true, $"{tab.Name}!C{row}", $"\"{rubro}\" is listed twice under {categoryName} › {conceptName}."));
                continue;
            }

            rubros.Add(rubro);
            places.Add(new Place(categoryName, conceptName, rubro, row));
        }

        return new MonthTab(
            [.. tree.Select(c => new Category(c.Name, [.. c.Concepts.Select(n => new Concept(n.Name, n.Rubros))]))],
            places, strays, ColumnLetters.Number(total));
    }

    private static bool Same(string a, string b) => TreeNames.Comparer.Equals(a, b);

    private static void Twice(IEnumerable<string> seen, string name, string where, string what, List<Finding> findings)
    {
        if (seen.Contains(name, TreeNames.Comparer))
        {
            findings.Add(new Finding(true, where, $"\"{name}\" is listed twice as a {what}."));
        }
    }

    /// <summary>A name: spaces and line breaks folded into one space (noted); one the app's rules refuse is an error.</summary>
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
