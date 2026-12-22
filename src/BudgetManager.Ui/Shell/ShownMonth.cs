using BudgetManager.Contracts.Budgeting;
using BudgetManager.Domain.Refusals;

namespace BudgetManager.Ui.Shell;

/// <summary>
/// The month the month screens show (Inicio, Ingresos, Presupuesto, Movimientos, through <see cref="MonthScreen"/>, which
/// holds how they load and catch up): one for the whole app (#91), so going from one screen to another keeps it. Until a
/// month other than the current one is picked (the arrows, an address, a save in another month) it is the current
/// month, and follows the device's date (<see cref="Following"/>). Once one is picked it stays until the app starts
/// again, or the current month is picked again.
/// </summary>
/// <param name="today">The device's date, now.</param>
public sealed class ShownMonth(Func<DateOnly> today)
{
    /// <summary>The address's query parameter with the month ("yyyy-MM", <see cref="Months"/>).</summary>
    public const string Parameter = "mes";

    private DateOnly? _picked;

    /// <summary>The month asked for last (its first day): the one picked, or the current month.</summary>
    public DateOnly Wanted => _picked ?? Months.Of(today());

    /// <summary>Whether no month is picked: the screens show the current month, whichever it is now.</summary>
    public bool Following => _picked is null;

    /// <summary>Picks the month of <paramref name="date"/>; the current month means following the date again.</summary>
    public void GoTo(DateOnly date)
    {
        var month = Months.Of(date);
        _picked = month == Months.Of(today()) ? null : month;
    }

    /// <summary>
    /// Asks for the month an address names (<see cref="Parameter"/>), when it is one entries may have (2000 to a year
    /// ahead, <see cref="Dates"/>) and not the one asked for already: true if the screen should load it. Anything else
    /// (no month, a wrong one) is ignored, and the screen sets its address right after.
    /// </summary>
    public bool FollowAddress(string? address)
    {
        if (Months.Parse(address) is not { } asked || !Dates.IsValid(asked, today()) || asked == Wanted)
        {
            return false;
        }

        GoTo(asked);
        return true;
    }
}
