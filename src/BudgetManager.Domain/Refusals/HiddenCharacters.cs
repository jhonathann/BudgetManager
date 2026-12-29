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
/// Unicode kind and Unicode's list of characters that show as nothing, so a name can't look like another one or look
/// blank. That is every formatting character (direction and joining marks, invisible operators, tags), the blank fillers
/// and selectors, and an emoji's joiner or style selector outside an emoji (🐕‍🦺, ❤️‍🔥, 👩🏽‍💻 and 1️⃣ are fine). The
/// kinds come with .NET itself, so the server needs no language data.</item>
/// </list>
/// </summary>
internal static class HiddenCharacters
{
    private static readonly char[] Invisible = ['\u200B', '\u2060', '\uFEFF', '\u00AD'];

    /// <summary>
    /// Unicode's default-ignorable characters (DerivedCoreProperties: they show as nothing, and the database's comparison
    /// skips them), as ranges, and the braille blank, which shows as nothing too.
    /// </summary>
    private static readonly (int First, int Last)[] Ignorable =
    [
        (0x00AD, 0x00AD), (0x034F, 0x034F), (0x061C, 0x061C), (0x115F, 0x1160), (0x17B4, 0x17B5), (0x180B, 0x180F),
        (0x200B, 0x200F), (0x202A, 0x202E), (0x2060, 0x206F), (0x2800, 0x2800), (0x3164, 0x3164), (0xFE00, 0xFE0F),
        (0xFEFF, 0xFEFF), (0xFFA0, 0xFFA0), (0xFFF0, 0xFFF8), (0x1BCA0, 0x1BCA3), (0x1D173, 0x1D17A), (0xE0000, 0xE0FFF),
    ];

    private const int Joiner = 0x200D;
    private const int EmojiStyle = 0xFE0F;
    private const int Keycap = 0x20E3;

    /// <summary>Below this, a symbol isn't taken for an emoji (©, ®, °, ™ are plain symbols).</summary>
    private const int FirstEmoji = 0x2195;

    /// <summary>Whether <paramref name="text"/> holds one (line breaks and tabs count only when not <paramref name="allowLineBreaks"/>).</summary>
    public static bool In(string text, bool allowLineBreaks) =>
        text.Any(c => (char.IsControl(c) && !(allowLineBreaks && c is '\n' or '\r' or '\t')) || Invisible.Contains(c));

    /// <summary>
    /// Whether a name holds anything invisible: a control, formatting or default-ignorable character, except an emoji's
    /// joiner between two emoji and its emoji-style selector after one (or inside a keycap, 1️⃣).
    /// </summary>
    public static bool InName(string text)
    {
        var runes = text.EnumerateRunes().ToList();
        for (var i = 0; i < runes.Count; i++)
        {
            var invisible = runes[i].Value switch
            {
                Joiner => !(IsEmojiBefore(runes, i) && i + 1 < runes.Count && IsEmoji(runes[i + 1])),
                EmojiStyle => !(i > 0 && (IsEmoji(runes[i - 1]) || (IsKeycapBase(runes[i - 1]) && i + 1 < runes.Count && runes[i + 1].Value == Keycap))),
                var value => Ignorable.Any(r => value >= r.First && value <= r.Last)
                    || Rune.GetUnicodeCategory(runes[i]) is UnicodeCategory.Format or UnicodeCategory.Control,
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
        if (before >= 1 && (runes[before].Value is EmojiStyle || IsSkinTone(runes[before])))
        {
            before--; // the emoji it styles is the one before it
        }

        return before >= 0 && IsEmoji(runes[before]);
    }

    private static bool IsEmoji(Rune rune) => rune.Value >= FirstEmoji && Rune.GetUnicodeCategory(rune) is UnicodeCategory.OtherSymbol;

    private static bool IsSkinTone(Rune rune) => rune.Value is >= 0x1F3FB and <= 0x1F3FF;

    /// <summary>A keycap's base (1️⃣, #️⃣): a digit, '#' or '*'.</summary>
    private static bool IsKeycapBase(Rune rune) => rune.Value is (>= '0' and <= '9') or '#' or '*';
}
