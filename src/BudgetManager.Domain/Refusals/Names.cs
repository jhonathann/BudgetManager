using System.Text;

namespace BudgetManager.Domain.Refusals;

/// <summary>
/// The one rule for names people type (members, devices, the category tree, accounts and institutions), so two names
/// that look the same are the same (#178):
/// <list type="bullet">
/// <item>a Spanish letter written as a letter and a separate accent («A» + ´) becomes the one letter («Á»); the server
/// has no language data to do this for every script, so other combinations stay as typed;</item>
/// <item>any other kind of space (a non-breaking one, pasted from a web page) becomes a plain space, a run of spaces
/// becomes one, and surrounding spaces are dropped;</item>
/// <item>what is left has 1 to <see cref="MaxLength"/> characters, none of them invisible
/// (<see cref="HiddenCharacters.InName"/>).</item>
/// </list>
/// The screens use the same limit.
/// </summary>
public static class Names
{
    public const int MaxLength = 100;

    /// <summary>Letters written with a separate accent, and the one letter each is.</summary>
    private static readonly Dictionary<(char Letter, char Accent), char> SpanishLetters = new()
    {
        [('a', '\u0301')] = 'á',
        [('e', '\u0301')] = 'é',
        [('i', '\u0301')] = 'í',
        [('o', '\u0301')] = 'ó',
        [('u', '\u0301')] = 'ú',
        [('A', '\u0301')] = 'Á',
        [('E', '\u0301')] = 'É',
        [('I', '\u0301')] = 'Í',
        [('O', '\u0301')] = 'Ó',
        [('U', '\u0301')] = 'Ú',
        [('u', '\u0308')] = 'ü',
        [('U', '\u0308')] = 'Ü',
        [('n', '\u0303')] = 'ñ',
        [('N', '\u0303')] = 'Ñ',
    };

    /// <summary>The name as it is kept (see the class), or a refusal naming the request field.</summary>
    /// <param name="name">What was typed.</param>
    /// <param name="field">The request field it came from, e.g. <c>displayName</c>.</param>
    /// <param name="what">What it names, for the message after «A», e.g. <c>member name</c>.</param>
    public static string Valid(string? name, string field, string what)
    {
        var kept = name is null ? null : Cleaned(name);
        if (string.IsNullOrEmpty(kept) || kept.Length > MaxLength || HiddenCharacters.InName(kept))
        {
            throw new InvalidValueException(field, $"A {what} needs 1 to {MaxLength} characters, none of them hidden (control or zero-width characters).");
        }

        return kept;
    }

    /// <summary>The letters joined, the spaces made plain and single, none around it.</summary>
    private static string Cleaned(string text)
    {
        var cleaned = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            var last = cleaned.Length > 0 ? cleaned[^1] : '\0';
            if (SpanishLetters.TryGetValue((last, c), out var letter))
            {
                cleaned[^1] = letter;
            }
            else if (char.IsWhiteSpace(c) && !char.IsControl(c))
            {
                if (last != ' ')
                {
                    cleaned.Append(' ');
                }
            }
            else
            {
                cleaned.Append(c);
            }
        }

        return cleaned.ToString().Trim();
    }
}
