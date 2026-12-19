using System.Globalization;

namespace BudgetManager.Contracts.Budgeting;

/// <summary>
/// A budget month: "yyyy-MM" (e.g. "2026-12") in addresses (<c>/api/income?month=2026-12</c>, where it filters a list;
/// <c>/api/allocations/2026-12</c>, where the month is what is read and saved), the month's first day in responses,
/// code and the database (as <c>budget_allocations.month</c>). Addresses are read and written here, once, for the
/// API and the screens.
/// </summary>
public static class Months
{
    /// <summary>The month's first day, or null when the text isn't "yyyy-MM".</summary>
    public static DateOnly? Parse(string? text) =>
        DateOnly.TryParseExact(text, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var first) ? first : null;

    /// <summary>The month a date is in: its first day.</summary>
    public static DateOnly Of(DateOnly date) => new(date.Year, date.Month, 1);

    /// <summary>The month a date is in, as an address writes it ("yyyy-MM").</summary>
    public static string Format(DateOnly date) => date.ToString("yyyy-MM", CultureInfo.InvariantCulture);
}
