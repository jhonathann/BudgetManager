namespace BudgetManager.Domain.Refusals;

/// <summary>
/// The rule for optional notes people type (an income's description, later a movement's note): surrounding spaces
/// are dropped, nothing left means no note, and a note has at most <see cref="MaxLength"/> characters.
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

        if (trimmed.Length > MaxLength)
        {
            throw new InvalidValueException(field, $"A note has at most {MaxLength} characters.");
        }

        return trimmed;
    }
}
