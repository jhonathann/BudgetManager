using BudgetManager.Domain.Refusals;

namespace BudgetManager.Ui.Shell;

/// <summary>
/// What every date field shares (Ingresos, Movimientos): the format it reads (d/M/yyyy, so 5/12/2026 reads as well as
/// 05/12/2026), the window a date may be in (<see cref="Dates"/>), and the error to show.
/// </summary>
public static class DateInput
{
    public const string Format = "d/M/yyyy";

    /// <summary>A day as the date picker holds it.</summary>
    public static DateTime Picker(DateOnly day) => day.ToDateTime(TimeOnly.MinValue);

    /// <summary>The day the picker holds; null when nothing could be read.</summary>
    public static DateOnly? Chosen(DateTime? picked) => picked is { } day ? DateOnly.FromDateTime(day) : null;

    /// <summary>
    /// The error for a date field: nothing chosen (empty, or typed in a way that can't be read), outside the window,
    /// or else the server's refusal of it, if any.
    /// </summary>
    /// <param name="chosen">The day read (<see cref="Chosen"/>).</param>
    /// <param name="typed">What is typed in the field.</param>
    /// <param name="today">The device's date (the family's, for a field <paramref name="untilToday"/>).</param>
    /// <param name="refused">The server's message for this date, until it changes.</param>
    /// <param name="untilToday">Whether the date is of something that has happened: until today (<see cref="Dates.IsUntilToday"/>), not a year ahead.</param>
    public static string? Error(DateOnly? chosen, string? typed, DateOnly today, string? refused, bool untilToday = false) => chosen switch
    {
        null => string.IsNullOrWhiteSpace(typed) ? "Elige la fecha." : "Escribe la fecha como dd/mm/aaaa.",
        { } day when untilToday && !Dates.IsUntilToday(day, today) => RuleTexts.DateUntilToday,
        { } day when !untilToday && !Dates.IsValid(day, today) => RuleTexts.Date,
        _ => refused,
    };

    /// <summary>The latest day a date field offers: today, or a year ahead (<see cref="Dates.Latest"/>).</summary>
    public static DateOnly Latest(DateOnly today, bool untilToday) => untilToday ? today : Dates.Latest(today);
}
