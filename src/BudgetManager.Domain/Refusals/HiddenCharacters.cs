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

    /// <summary>Whether <paramref name="text"/> holds one (line breaks and tabs count only when not <paramref name="allowLineBreaks"/>).</summary>
    public static bool In(string text, bool allowLineBreaks) =>
        text.Any(c => (char.IsControl(c) && !(allowLineBreaks && c is '\n' or '\r' or '\t')) || Invisible.Contains(c));
}
