namespace BudgetManager.Domain.Refusals;

/// <summary>
/// The one rule for names people type (members, devices, the category tree, accounts and institutions): any other kind
/// of space (a non-breaking one, pasted from a web page) becomes a plain space, surrounding spaces are dropped, and what
/// is left has 1 to <see cref="MaxLength"/> characters, none of them hidden (<see cref="HiddenCharacters"/>: control,
/// zero-width, direction or joining marks). An accent written as a separate mark is kept as typed: the server has no
/// language data to join it to its letter (#178). The screens use the same limit.
/// </summary>
public static class Names
{
    public const int MaxLength = 100;

    /// <summary>The name with plain spaces and none around it, or a refusal naming the request field.</summary>
    /// <param name="name">What was typed.</param>
    /// <param name="field">The request field it came from, e.g. <c>displayName</c>.</param>
    /// <param name="what">What it names, for the message after «A», e.g. <c>member name</c>.</param>
    public static string Valid(string? name, string field, string what)
    {
        var trimmed = name is null ? null : PlainSpaces(name).Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > MaxLength || HiddenCharacters.In(trimmed, allowLineBreaks: false) || HiddenCharacters.MarkIn(trimmed))
        {
            throw new InvalidValueException(field, $"A {what} needs 1 to {MaxLength} characters, none of them hidden (control or zero-width characters).");
        }

        return trimmed;
    }

    /// <summary>The text with every space that isn't a plain one, a tab or a line break made a plain one.</summary>
    private static string PlainSpaces(string text) =>
        string.Create(text.Length, text, (chars, source) =>
        {
            for (var i = 0; i < source.Length; i++)
            {
                chars[i] = char.IsWhiteSpace(source[i]) && !char.IsControl(source[i]) ? ' ' : source[i];
            }
        });
}
