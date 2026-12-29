namespace BudgetManager.Domain.Refusals;

/// <summary>
/// The rule for optional notes people type (an income's description, a movement's merchant and note): surrounding
/// spaces are dropped, nothing left means no note, and a note has at most <see cref="MaxLength"/> characters. Line
/// breaks and tabs are fine; other hidden characters aren't (<see cref="HiddenCharacters"/>: some would make a save
/// fail for good). Unlike names, a note isn't compared or grouped, so it keeps the other invisible characters
/// (<see cref="HiddenCharacters.InName"/> is for names only).
/// </summary>
public static class Notes
{
    public const int MaxLength = 200;

    /// <summary>The note without surrounding spaces (null when there's none), or a refusal naming the request field.</summary>
    public static string? Valid(string? note, string field)
    {
        var trimmed = note?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        if (trimmed.Length > MaxLength || HiddenCharacters.In(trimmed, allowLineBreaks: true))
        {
            throw new InvalidValueException(field, $"A note has at most {MaxLength} characters, and no hidden characters (control or zero-width) other than line breaks and tabs.");
        }

        return trimmed;
    }
}
