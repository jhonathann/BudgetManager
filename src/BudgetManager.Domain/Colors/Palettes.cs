using BudgetManager.Domain.Refusals;

namespace BudgetManager.Domain.Colors;

/// <summary>
/// The rules a palette of colours follows (#91: <see cref="Categories.CategoryColors"/>,
/// <see cref="Members.MemberColors"/>): a colour is one of the palette's, written "#RRGGBB" in upper case, and a new
/// item takes the first one no other item has.
/// </summary>
internal static class Palettes
{
    /// <summary>The colour as stored (upper case), or a refusal naming the request field when it isn't in the palette.</summary>
    /// <param name="palette">The colours allowed.</param>
    /// <param name="color">The colour asked for, e.g. <c>#5bd46a</c>.</param>
    /// <param name="field">The request field it came from.</param>
    /// <param name="what">What has the colour, for the refusal ("category").</param>
    public static string Valid(IReadOnlyList<string> palette, string? color, string field, string what)
    {
        var stored = color?.ToUpperInvariant();
        if (stored is null || !palette.Contains(stored, StringComparer.Ordinal))
        {
            throw new InvalidValueException(field, $"A {what}'s colour is one of {string.Join(", ", palette)}.");
        }

        return stored;
    }

    /// <summary>
    /// The first colour in the palette that none of <paramref name="used"/> is; with all of them used, the palette
    /// starts again (one item past its length gets the first colour, the next the second…).
    /// </summary>
    public static string FirstFree(IReadOnlyList<string> palette, IReadOnlyCollection<string> used)
    {
        ArgumentNullException.ThrowIfNull(used);
        return palette.FirstOrDefault(c => !used.Contains(c, StringComparer.Ordinal)) ?? palette[used.Count % palette.Count];
    }
}
