using System.Globalization;

namespace BudgetManager.Ui.Shell;

/// <summary>
/// How moments, dates and amounts read on screen, in Spanish (D28): moments in the device's own time zone (the
/// browser's, through the app's TimeProvider, so tests can fix it), amounts in pesos. It also gives the device's date
/// (<see cref="Today"/>), which forms start from, and the family's (<see cref="FamilyToday"/>), for what must have
/// happened by the API's today (an account's record, D35).
/// </summary>
public sealed class Formats(TimeProvider time)
{
    /// <summary>The screens' culture: Colombian Spanish (dates, numbers; also what forms read amounts with).</summary>
    public static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es-CO");

    /// <summary>A moment, e.g. "13 dic 2026, 10:05 a. m.".</summary>
    public string When(DateTimeOffset moment) => Local(moment).ToString("d MMM yyyy, h:mm tt", Spanish);

    /// <summary>
    /// An amount as the screens show it: in whole pesos (COP, D17), e.g. "$ 150.000", rounded half away from zero
    /// (#91: centavos say nothing to the family; what is stored keeps them). Less than half a peso either way is "$ 0".
    /// </summary>
    public static string Money(decimal amount) => Pesos(Math.Round(amount, 0, MidpointRounding.AwayFromZero));

    /// <summary>
    /// An amount exactly, with cents only when it has them ("-$ 1.250,50"): what a form will save. Built from the number
    /// format, not the currency one: the browser's trimmed culture data writes "150.000 COP" instead.
    /// </summary>
    public static string ExactMoney(decimal amount) => Pesos(amount);

    private static string Pesos(decimal amount) =>
        $"{(amount < 0 ? "-" : "")}$\u00A0{Math.Abs(amount).ToString(decimal.Truncate(amount) == amount ? "N0" : "N2", Spanish)}";

    /// <summary>
    /// An amount in a few characters, for tables and charts where every figure is short (D34): from a million up in
    /// millones with two decimals ("8,41 M"), from a thousand in whole thousands ("412 mil"), below it in pesos ("500"),
    /// each rounded half away from zero (so $ 999.600 reads "1,00 M", not "1.000 mil").
    /// </summary>
    public static string Compact(decimal amount)
    {
        var size = Math.Abs(amount);
        var pesos = Math.Round(size, 0, MidpointRounding.AwayFromZero);
        var thousands = Math.Round(size / 1000m, 0, MidpointRounding.AwayFromZero);
        var text = pesos < 1000 ? pesos.ToString("N0", Spanish)
            : thousands < 1000 ? $"{thousands.ToString("N0", Spanish)}\u00A0mil"
            : $"{Math.Round(size / 1_000_000m, 2, MidpointRounding.AwayFromZero).ToString("N2", Spanish)}\u00A0M";
        return amount < 0 && text != "0" ? "-" + text : text;
    }

    /// <summary>
    /// A round figure on a chart's axis (D35, #203), as short as it can be written: "$ 12,5 M" (millones), "$ 500 mil",
    /// "$ 0"; to three decimals.
    /// </summary>
    public static string AxisMoney(decimal amount)
    {
        var size = Math.Abs(amount);
        var (unit, name) = size >= 1_000_000m ? (1_000_000m, "\u00A0M") : size >= 1_000m ? (1_000m, "\u00A0mil") : (1m, "");
        return $"{(amount < 0 ? "-" : "")}$\u00A0{(size / unit).ToString("#,0.###", Spanish)}{name}";
    }

    /// <summary>
    /// A change with its sign, «+ $ 1.000.000» or «− $ 300.000» (D35): the minus is the typographic one (U+2212), wider
    /// than <see cref="Money"/>'s hyphen, so a change reads apart from an amount that is owed.
    /// </summary>
    public static string SignedMoney(decimal change) => (change < 0 ? "−\u00A0" : "+\u00A0") + Money(Math.Abs(change));

    /// <summary>A change's colour class (budget.css): <c>up</c> (more is better), <c>down</c>, or <c>flat</c> for none.</summary>
    public static string Tone(decimal? change) => change switch { > 0 => "up", < 0 => "down", _ => "flat" };

    /// <summary>
    /// A yearly rate (D35's XIRR, 0.089 = 8,9 %) to one decimal, its minus the typographic one as a change's; «—» with no
    /// rate (too soon, or none to find).
    /// </summary>
    public static string Rate(decimal? rate) => rate is { } r ? (OneDecimal(r) < 0 ? "−" : "") + OneDecimalPercent(r) : "—";

    /// <summary>A gain or a change as a share, with its sign, e.g. «+12,4 %»; none when it rounds to 0,0 % (D35).</summary>
    public static string SignedRate(decimal share) => OneDecimal(share) switch { > 0 => "+", < 0 => "−", _ => "" } + OneDecimalPercent(share);

    /// <summary>A share of 0 to 1 as a whole percentage, e.g. "35 %" (a table's shares, D34).</summary>
    public static string WholePercent(decimal share) => Percent(Math.Round(share, 2, MidpointRounding.AwayFromZero));

    /// <summary>A month's name alone, e.g. "Marzo" (within a known year).</summary>
    public static string MonthName(DateOnly month) => Capitalized(month.ToString("MMMM", Spanish));

    /// <summary>A month's name within a sentence, e.g. "marzo".</summary>
    public static string MonthNameInText(DateOnly month) => month.ToString("MMMM", Spanish);

    /// <summary>A month's short name, e.g. "Mar" (a table's columns).</summary>
    public static string MonthShort(DateOnly month) => Capitalized(month.ToString("MMM", Spanish).TrimEnd('.'));

    /// <summary>A budget month as a title, e.g. "Diciembre de 2026".</summary>
    public static string Month(DateOnly month) => Capitalized(MonthInText(month));

    /// <summary>A budget month within a sentence, e.g. "noviembre de 2026".</summary>
    public static string MonthInText(DateOnly month) => month.ToString("MMMM 'de' yyyy", Spanish);

    /// <summary>How many of something, in Spanish: "1 rubro", "3 rubros", "0 rubros".</summary>
    public static string Count(int count, string one, string many) => count == 1 ? $"1 {one}" : $"{count} {many}";

    /// <summary>A share of 0 to 1 as a percentage, e.g. "35 %" or "12,5 %".</summary>
    public static string Percent(decimal share) => $"{(share * 100).ToString("0.##", Spanish)}\u00A0%";

    // A share as a percentage to one decimal, half away from zero; its sign, from the figure shown (−0,04 % reads 0,0 %).
    private static decimal OneDecimal(decimal share) => Math.Round(share * 100, 1, MidpointRounding.AwayFromZero);

    private static string OneDecimalPercent(decimal share) => $"{Math.Abs(OneDecimal(share)).ToString("0.0", Spanish)}\u00A0%";

    /// <summary>A day in a month already shown, e.g. "15 dic".</summary>
    public static string Day(DateOnly date) => date.ToString("d MMM", Spanish);

    /// <summary>A day as a heading, e.g. "Sábado 19 de diciembre".</summary>
    public static string DayHeading(DateOnly date) => Capitalized(date.ToString("dddd d 'de' MMMM", Spanish));

    /// <summary>A date in a table of dates over years, e.g. "13/12/2026" (an account's records, D35).</summary>
    public static string Date(DateOnly date) => date.ToString("dd/MM/yyyy", Spanish);

    /// <summary>A day with its date, e.g. "Lunes 30/11/2026" (the movement form's chosen day, #91).</summary>
    public static string DayAndDate(DateOnly date) => Capitalized(date.ToString("dddd dd/MM/yyyy", Spanish));

    /// <summary>Today's date where the device is.</summary>
    public DateOnly Today() => DateOnly.FromDateTime(Local(time.GetUtcNow()).DateTime);

    /// <summary>Today's date for the family (Bogotá's, <c>Dates.FamilyToday</c>), whatever the device's: the API's limit for a record.</summary>
    public DateOnly FamilyToday() => BudgetManager.Domain.Refusals.Dates.FamilyToday(time);

    /// <summary>A time of day, e.g. "10:15 a. m.".</summary>
    public string Time(DateTimeOffset moment) => Local(moment).ToString("h:mm tt", Spanish);

    private static string Capitalized(string text) => char.ToUpper(text[0], Spanish) + text[1..];

    private DateTimeOffset Local(DateTimeOffset moment) => TimeZoneInfo.ConvertTime(moment, time.LocalTimeZone);
}
