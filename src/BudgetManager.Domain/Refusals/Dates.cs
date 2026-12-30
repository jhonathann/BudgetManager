namespace BudgetManager.Domain.Refusals;

/// <summary>
/// The rules for the dates people type, from <see cref="Earliest"/> (old enough for the spreadsheet's history, #27).
/// Anything else is almost surely a typo (2062 for 2026) that would file the entry where nobody looks.
/// <list type="bullet">
/// <item>When an income was received or a movement happened: to a year after today (<see cref="Valid"/>).</item>
/// <item>When something was noted that has happened (an account's value, D35): to the family's today
/// (<see cref="ValidUntilToday"/>, which reads <see cref="FamilyToday"/> itself).</item>
/// </list>
/// </summary>
public static class Dates
{
    public static readonly DateOnly Earliest = new(2000, 1, 1);

    /// <summary>
    /// Today, for <see cref="Valid"/> and <see cref="IsValid"/> (a received or happened date, up to a year ahead): the UTC
    /// date on purpose. It is the family's date (Bogotá) or the day after, so the
    /// server is never stricter than a form on their devices.
    /// </summary>
    public static DateOnly Today(TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(time);
        return DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
    }

    /// <summary>
    /// The family's date: Bogotá's, UTC−5 all year (Colombia has no daylight saving), so a value noted in the evening
    /// can't be dated tomorrow (#178, the user's choice). A fixed offset: the server needs no time-zone data.
    /// </summary>
    public static DateOnly FamilyToday(TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(time);
        return FamilyDate(time.GetUtcNow());
    }

    /// <summary>The family's date at a moment (<see cref="FamilyToday"/>).</summary>
    public static DateOnly FamilyDate(DateTimeOffset moment) => DateOnly.FromDateTime(moment.UtcDateTime.AddHours(-5));

    /// <summary>The latest date accepted, a year after <paramref name="today"/>.</summary>
    public static DateOnly Latest(DateOnly today) => today.AddYears(1);

    public static bool IsValid(DateOnly date, DateOnly today) => date >= Earliest && date <= Latest(today);

    /// <summary>Whether entries may have dates in <paramref name="year"/>: from the earliest's year to the latest's (a year view's, D34).</summary>
    public static bool IsValidYear(int year, DateOnly today) => year >= Earliest.Year && year <= Latest(today).Year;

    /// <summary>
    /// A date for something that has happened (an account's value noted on a day, D35): from <see cref="Earliest"/> to
    /// the family's today (<see cref="FamilyToday"/>, not <see cref="Today"/>, so an evening can't note tomorrow), or a
    /// refusal naming the request field.
    /// </summary>
    public static DateOnly ValidUntilToday(DateOnly date, TimeProvider time, string field)
    {
        var today = FamilyToday(time);
        return IsUntilToday(date, today)
            ? date
            : throw new InvalidValueException(field, $"A date from {Earliest:yyyy-MM-dd} to today ({today:yyyy-MM-dd}).");
    }

    /// <summary>Whether a date is one <see cref="ValidUntilToday"/> takes, <paramref name="today"/> being the family's (a form checks it too).</summary>
    public static bool IsUntilToday(DateOnly date, DateOnly today) => date >= Earliest && date <= today;

    /// <summary>The date as it is, or a refusal naming the request field.</summary>
    public static DateOnly Valid(DateOnly date, DateOnly today, string field) =>
        IsValid(date, today)
            ? date
            : throw new InvalidValueException(field, $"A date from {Earliest:yyyy-MM-dd} to a year after today ({Latest(today):yyyy-MM-dd}).");
}
