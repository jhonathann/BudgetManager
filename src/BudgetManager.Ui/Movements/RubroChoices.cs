using System.Globalization;
using BudgetManager.Contracts.Categories;
using BudgetManager.Ui.Shell;

namespace BudgetManager.Ui.Movements;

/// <summary>
/// A rubro as the movement screen shows it: its name, where it sits in the tree ("Comida › Mercado"), whether it is
/// archived, and its category (to filter by it, and colour its movements, #91).
/// </summary>
public sealed record RubroChoice(Guid Id, string Name, string Path, bool Archived, Guid CategoryId = default, string? Color = null)
{
    /// <summary>How it reads in the form: an archived one says so.</summary>
    public string Label => Archived ? $"{Name} (archivado)" : Name;
}

/// <summary>
/// The family's rubros, in the family's order (<c>CategoryOrder</c>), from the whole tree with archived items, so a
/// movement in a rubro archived since keeps its name (#24: it may keep that rubro). A new movement, or an edit moving
/// one, is offered only active rubros (archiving an item archives everything under it, so an active rubro's path is
/// active too).
/// </summary>
public sealed class RubroChoices
{
    private const CompareOptions Loosely = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;

    private readonly List<RubroChoice> _all;
    private readonly Dictionary<Guid, RubroChoice> _byId;

    public RubroChoices(IReadOnlyList<CategoryResponse> tree)
    {
        ArgumentNullException.ThrowIfNull(tree);
        _all =
        [
            .. from category in tree
               from concept in category.Concepts
               from rubro in concept.Rubros
               select new RubroChoice(rubro.Id, rubro.Name, $"{category.Name} › {concept.Name}", rubro.ArchivedAt is not null, category.Id, category.Color),
        ];
        _byId = _all.ToDictionary(r => r.Id);
    }

    /// <summary>Whether any rubro is active: without one, no movement can be logged.</summary>
    public bool AnyActive => _all.Exists(r => !r.Archived);

    /// <summary>The rubro with this id; null for one not in the tree read (made after it).</summary>
    public RubroChoice? Find(Guid id) => _byId.GetValueOrDefault(id);

    /// <summary>What the form offers: the active rubros, and the movement's own rubro when it was archived since.</summary>
    public IReadOnlyList<RubroChoice> Offered(Guid? current) => [.. _all.Where(r => !r.Archived || r.Id == current)];

    /// <summary>
    /// The choices that match what is typed: every word of it is in the rubro's name or its path, ignoring case and
    /// accents ("mercado" finds "Mercado", "cafe" finds "Café"). Nothing typed matches them all.
    /// </summary>
    public static IEnumerable<RubroChoice> Search(IEnumerable<RubroChoice> choices, string? typed) =>
        choices.Where(c => Matches(typed, c.Name, c.Path));

    /// <summary>
    /// Whether every word typed is in one of the texts, ignoring case and accents ("cafe" finds "Café"); nothing typed
    /// matches. Also how Movimientos' search finds a movement by its rubro, merchant or note (#91).
    /// </summary>
    public static bool Matches(string? typed, params string?[] texts)
    {
        var words = (typed ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return words.All(word => texts.Any(text => text is not null && Formats.Spanish.CompareInfo.IndexOf(text, word, Loosely) >= 0));
    }
}
