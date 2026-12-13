using System.Globalization;

namespace BudgetManager.Ui.Shell;

/// <summary>
/// How moments read on screen, in Spanish (D28), in the device's own time zone (the browser's, through the app's
/// TimeProvider, so tests can fix it).
/// </summary>
public sealed class Formats(TimeProvider time)
{
    private static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es-CO");

    /// <summary>A moment, e.g. "13 dic 2026, 10:05 a. m.".</summary>
    public string When(DateTimeOffset moment) => Local(moment).ToString("d MMM yyyy, h:mm tt", Spanish);

    /// <summary>A time of day, e.g. "10:15 a. m.".</summary>
    public string Time(DateTimeOffset moment) => Local(moment).ToString("h:mm tt", Spanish);

    private DateTimeOffset Local(DateTimeOffset moment) => TimeZoneInfo.ConvertTime(moment, time.LocalTimeZone);
}
