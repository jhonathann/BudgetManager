using System.Globalization;

namespace BudgetManager.Contracts.Wealth;

/// <summary>
/// A day in an address: "yyyy-MM-dd" (e.g. "2026-11-30", <c>/api/wealth/entries?on=2026-11-30</c>, #181). Read and
/// written here, once, for the API and the screens, as <c>Months</c> does for a month.
/// </summary>
public static class Days
{
    /// <summary>The day, or null when the text isn't "yyyy-MM-dd".</summary>
    public static DateOnly? Parse(string? text) =>
        DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;

    /// <summary>The day as an address writes it ("yyyy-MM-dd").</summary>
    public static string Format(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
