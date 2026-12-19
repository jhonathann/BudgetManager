namespace BudgetManager.Domain.Refusals;

/// <summary>
/// The one rule for names people type (members, devices, the category tree): surrounding spaces are dropped, and
/// what is left has 1 to <see cref="MaxLength"/> characters, none of them a control character (invisible, and the
/// database can't keep some of them, such as <c>\0</c>). The screens use the same limit.
/// </summary>
public static class Names
{
    public const int MaxLength = 100;

    /// <summary>The name without surrounding spaces, or a refusal naming the request field.</summary>
    /// <param name="name">What was typed.</param>
    /// <param name="field">The request field it came from, e.g. <c>displayName</c>.</param>
    /// <param name="what">What it names, for the message, e.g. <c>member name</c>.</param>
    public static string Valid(string? name, string field, string what)
    {
        var trimmed = name?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > MaxLength || trimmed.Any(char.IsControl))
        {
            throw new InvalidValueException(field, $"A {what} needs 1 to {MaxLength} characters, none of them a control character.");
        }

        return trimmed;
    }
}
