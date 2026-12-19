namespace BudgetManager.Domain.Refusals;

/// <summary>
/// The rule for optional notes people type (an income's description, a movement's merchant and note): surrounding
/// spaces are dropped, nothing left means no note, and a note has at most <see cref="MaxLength"/> characters. Line
/// breaks and tabs are fine; other control characters aren't (invisible, and the database can't keep some of them,
/// such as <c>\0</c>, which would make a save fail for good).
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

        if (trimmed.Length > MaxLength || trimmed.Any(c => char.IsControl(c) && c is not ('\n' or '\r' or '\t')))
        {
            throw new InvalidValueException(field, $"A note has at most {MaxLength} characters, and no control characters other than line breaks and tabs.");
        }

        return trimmed;
    }
}
