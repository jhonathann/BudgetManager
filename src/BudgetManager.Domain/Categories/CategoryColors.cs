using BudgetManager.Domain.Refusals;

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
    public static string Valid(string? color, string field)
    {
        var stored = color?.ToUpperInvariant();
        if (stored is null || !Palette.Contains(stored, StringComparer.Ordinal))
        {
            throw new InvalidValueException(field, $"A category's colour is one of {string.Join(", ", Palette)}.");
        }

        return stored;
    }

    /// <summary>
    /// The colour a new category gets: the first in the palette that no category in <paramref name="used"/> has; with all
    /// of them used, the palette starts again (the 15th category gets the first colour, the 16th the second…).
    /// </summary>
    /// <param name="used">The colours of the active categories.</param>
    public static string FirstFree(IReadOnlyCollection<string> used)
    {
        ArgumentNullException.ThrowIfNull(used);
        return Palette.FirstOrDefault(c => !used.Contains(c, StringComparer.Ordinal)) ?? Palette[used.Count % Palette.Count];
    }
}
