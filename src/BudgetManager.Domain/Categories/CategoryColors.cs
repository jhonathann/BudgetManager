using BudgetManager.Domain.Colors;

namespace BudgetManager.Domain.Categories;

/// <summary>
/// The colours a category can have (#91): the redesign's palette, chosen to read on its dark surfaces and apart from
/// the status colours. A category's colour is one of them, written "#RRGGBB" (upper case). New categories, and the
/// existing ones when colours came in, take them in this order (<see cref="FirstFree"/>).
/// </summary>
public static class CategoryColors
{
    /// <summary>The palette, in the order categories take it.</summary>
    public static IReadOnlyList<string> Palette { get; } =
    [
        "#5BD46A", "#8FA3B8", "#A6EBAE", "#7FB2FF", "#F49AC1", "#5FD4D0", "#B69CFF",
        "#F5C451", "#FF9F6B", "#E8E27A", "#6FD6A8", "#9CC3FF", "#E6A6FF", "#FF7FA8",
    ];

    /// <summary>The colour as stored (upper case), or a refusal naming the request field when it isn't in the palette.</summary>
    /// <param name="color">The colour asked for, e.g. <c>#5bd46a</c>.</param>
    /// <param name="field">The request field it came from.</param>
    public static string Valid(string? color, string field) => Palettes.Valid(Palette, color, field, "category");

    /// <summary>
    /// The colour a new category gets: the first in the palette that no category in <paramref name="used"/> has; with all
    /// of them used, the palette starts again (the 15th category gets the first colour, the 16th the second…).
    /// </summary>
    /// <param name="used">The colours of the active categories.</param>
    public static string FirstFree(IReadOnlyCollection<string> used) => Palettes.FirstFree(Palette, used);

    /// <summary>
    /// The colours a category is offered to pick (#91, the user's choice): those no active category has, and its own
    /// (when editing); when none is free apart from its own, the whole palette again, so there is always a choice. The
    /// server accepts any of the palette, so two can still share one (an import, two admins at once).
    /// </summary>
    /// <param name="used">The colours of the active categories (its own among them or not: either way it is offered).</param>
    /// <param name="own">The category's own colour, or null for a new one.</param>
    public static IReadOnlyList<string> Offered(IReadOnlyCollection<string> used, string? own)
    {
        ArgumentNullException.ThrowIfNull(used);
        var anyFree = Palette.Any(c => c != own && !used.Contains(c, StringComparer.Ordinal));
        return anyFree ? [.. Palette.Where(c => c == own || !used.Contains(c, StringComparer.Ordinal))] : Palette;
    }
}
