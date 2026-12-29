namespace BudgetManager.Domain.Refusals;

/// <summary>
/// Characters a typed name or note may not hold: control characters (invisible, and the database can't keep some of
/// them, such as <c>\0</c>), and the invisible ones a paste brings along (zero-width space, word joiner, byte order mark,
/// soft hyphen), which would let "Mercado" and "Mercado" + one of them look like the same name. The zero-width joiner
/// inside emoji (🐕‍🦺) is fine.
/// </summary>
internal static class HiddenCharacters
{
    private static readonly char[] Invisible = ['\u200B', '\u2060', '\uFEFF', '\u00AD'];

    /// <summary>
    /// The direction and joining marks a paste brings (#178): a name holding one looks like another, or shows reversed.
    /// </summary>
    private static readonly char[] Marks =
        ['\u200C', '\u200E', '\u200F', '\u061C', '\u202A', '\u202B', '\u202C', '\u202D', '\u202E', '\u2066', '\u2067', '\u2068', '\u2069'];

    /// <summary>Whether <paramref name="text"/> holds one (line breaks and tabs count only when not <paramref name="allowLineBreaks"/>).</summary>
    public static bool In(string text, bool allowLineBreaks) =>
        text.Any(c => (char.IsControl(c) && !(allowLineBreaks && c is '\n' or '\r' or '\t')) || Invisible.Contains(c));

    /// <summary>
    /// Whether <paramref name="text"/> holds a direction or joining mark, or a zero-width joiner outside an emoji (one
    /// that doesn't follow an emoji's character or its emoji-style selector).
    /// </summary>
    public static bool MarkIn(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (Marks.Contains(text[i]) || (text[i] == '\u200D' && (i == 0 || !(char.IsLowSurrogate(text[i - 1]) || text[i - 1] == '\uFE0F'))))
            {
                return true;
            }
        }

        return false;
    }
}
