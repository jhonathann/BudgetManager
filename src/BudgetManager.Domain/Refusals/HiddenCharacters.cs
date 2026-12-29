using System.Globalization;
using System.Text;

namespace BudgetManager.Domain.Refusals;

/// <summary>
/// Characters typed text may not hold.
/// <list type="bullet">
/// <item><see cref="In"/>, for notes (and names): control characters (invisible, and the database can't keep some of
/// them, such as <c>\0</c>), and the invisible ones a paste brings along most (zero-width space, word joiner, byte order
/// mark, soft hyphen).</item>
/// <item><see cref="InName"/>, for names only, which are compared and grouped (#178): every invisible character by its
/// Unicode kind, so a name can't look like another one or look blank. That is every formatting character (direction
/// and joining marks, invisible operators, tags), the blank fillers, and an emoji's joiner or style selector outside an
/// emoji (🐕‍🦺, ❤️‍🔥 and 👩🏽‍💻 are fine). The kinds come with .NET itself, so the server needs no language data.</item>
/// </list>
/// </summary>
internal static class HiddenCharacters
{
    private static readonly char[] Invisible = ['\u200B', '\u2060', '\uFEFF', '\u00AD'];

    /// <summary>Characters that show as nothing though no formatting kind says so: blank fillers and a joiner of marks.</summary>
    private static readonly int[] Blanks = [0x034F, 0x115F, 0x1160, 0x17B4, 0x17B5, 0x2800, 0x3164, 0xFFA0];

    private const int Joiner = 0x200D;

    /// <summary>Whether <paramref name="text"/> holds one (line breaks and tabs count only when not <paramref name="allowLineBreaks"/>).</summary>
    public static bool In(string text, bool allowLineBreaks) =>
        text.Any(c => (char.IsControl(c) && !(allowLineBreaks && c is '\n' or '\r' or '\t')) || Invisible.Contains(c));

    /// <summary>Whether a name holds anything invisible: a control or formatting character, a blank, or an emoji's joiner or selector outside an emoji.</summary>
    public static bool InName(string text)
    {
        var runes = text.EnumerateRunes().ToList();
        for (var i = 0; i < runes.Count; i++)
        {
            var rune = runes[i];
            var invisible = rune.Value switch
            {
                Joiner => !(IsEmojiBefore(runes, i) && i + 1 < runes.Count && IsEmoji(runes[i + 1])),
                >= 0xFE00 and <= 0xFE0F => !(i > 0 && (IsEmoji(runes[i - 1]) || IsKeycapBase(runes[i - 1]))),
                _ => Blanks.Contains(rune.Value) || Rune.GetUnicodeCategory(rune) is UnicodeCategory.Format or UnicodeCategory.Control,
            };
            if (invisible)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>An emoji just before <paramref name="i"/>, past one style selector or skin tone.</summary>
    private static bool IsEmojiBefore(List<Rune> runes, int i)
    {
        var before = i - 1;
        if (before >= 1 && (runes[before].Value is 0xFE0F || IsSkinTone(runes[before])))
        {
            before--; // the emoji it styles is the one before it
        }

        return before >= 0 && IsEmoji(runes[before]);
    }

    private static bool IsEmoji(Rune rune) => Rune.GetUnicodeCategory(rune) is UnicodeCategory.OtherSymbol;

    private static bool IsSkinTone(Rune rune) => rune.Value is >= 0x1F3FB and <= 0x1F3FF;

    /// <summary>A keycap's base (1️⃣, #️⃣): a digit, '#' or '*'.</summary>
    private static bool IsKeycapBase(Rune rune) => rune.Value is (>= '0' and <= '9') or '#' or '*';
}
