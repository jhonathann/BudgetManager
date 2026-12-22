using BudgetManager.Contracts.Budgeting;
using BudgetManager.Domain.Refusals;

namespace BudgetManager.Ui.Shell;

/// <summary>
/// The month the month screens show (Inicio, Ingresos, Presupuesto, Movimientos, through <see cref="MonthScreen"/>): one
/// for the whole app (#91), so going from one screen to another keeps it. Until a month other than the current one is
/// picked (the arrows, an address, a save in another month) it is the current month, and follows the device's date, so
/// an app left open into a new month shows the new one. Once one is picked it stays until the app starts again, or the
/// current month is picked again. It is the one asked for last, which the arrows move from (<see cref="MonthArrows"/>).
/// When the newest load fails with a month on screen, what is asked for goes back to that month, so the arrows move from
/// the month shown.
/// </summary>
/// <param name="today">The device's date, now.</param>
public sealed class ShownMonth(Func<DateOnly> today)
{
    /// <summary>The address's query parameter with the month ("yyyy-MM", <see cref="Months"/>).</summary>
    public const string Parameter = "mes";

    private DateOnly? _picked;

    /// <summary>The month asked for last (its first day): the one picked, or the current month.</summary>
    public DateOnly Wanted => _picked ?? Months.Of(today());

    public void Go(int months) => Pick(Wanted.AddMonths(months));

    public void GoTo(DateOnly date) => Pick(date);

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

        Pick(asked);
        return true;
    }

    /// <summary>Loads the month asked for into <paramref name="loads"/> (D29's rules: <see cref="Loads{T}"/>).</summary>
    /// <param name="loads">The screen's data.</param>
    /// <param name="load">Loads a month (its first day).</param>
    /// <param name="monthOf">The month a loaded answer is for.</param>
    /// <param name="onScreen">Whether the screen that asked is still on view: only then does a failed load move what is
    /// asked for back to the month it shows (a screen already left must not change it for the one on view now). On view,
    /// a newer ask has a newer load, which overtakes this one (<see cref="Loads{T}"/>).</param>
    public async Task LoadAsync<T>(Loads<T> loads, Func<DateOnly, Task<ApiResult<T>>> load, Func<T, DateOnly> monthOf, Func<bool> onScreen)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(loads);
        ArgumentNullException.ThrowIfNull(load);
        ArgumentNullException.ThrowIfNull(monthOf);
        ArgumentNullException.ThrowIfNull(onScreen);
        var asked = Wanted;
        if (!await loads.LoadAsync(() => load(asked)) && loads.Value is { } current && onScreen())
        {
            Pick(monthOf(current));
        }
    }

    // A month other than the current one is a pick; the current one goes back to following the date.
    private void Pick(DateOnly date)
    {
        var month = Months.Of(date);
        _picked = month == Months.Of(today()) ? null : month;
    }
}
