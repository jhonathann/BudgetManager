using BudgetManager.Contracts.Budgeting;
using BudgetManager.Domain.Refusals;
using Microsoft.AspNetCore.Components;

namespace BudgetManager.Ui.Shell;

/// <summary>
/// The month the month screens show (Inicio, Ingresos, Presupuesto, Movimientos): one for the whole app (#91), so going
/// from one screen to another keeps it, and it starts on the device's month each time the app starts. It is the one
/// asked for last, which the arrows move from (<see cref="MonthArrows"/>), and how it loads. When the newest load fails
/// with a month on screen, what is asked for goes back to that month, so the arrows move from the month shown. A screen
/// also keeps it in its address (<c>?mes=2026-10</c>, <see cref="Parameter"/>), so a reload or a link opens that month.
/// </summary>
/// <param name="today">The device's date when the app starts: the screens start on its month.</param>
public sealed class ShownMonth(DateOnly today)
{
    /// <summary>The address's query parameter with the month ("yyyy-MM", <see cref="Months"/>).</summary>
    public const string Parameter = "mes";

    /// <summary>The month asked for last (its first day).</summary>
    public DateOnly Wanted { get; private set; } = Months.Of(today);

    public void Go(int months) => Wanted = Wanted.AddMonths(months);

    public void GoTo(DateOnly date) => Wanted = Months.Of(date);

    /// <summary>
    /// Asks for the month an address names (<see cref="Parameter"/>), when it is one entries may have (2000 to a year
    /// ahead, <see cref="Dates"/>) and not the one asked for already: true if the screen should load it. Anything else
    /// (no month, a wrong one) is ignored, and the address is set right after the next load (<see cref="ShowIn"/>).
    /// </summary>
    public bool Take(string? address, DateOnly today)
    {
        if (Months.Parse(address) is not { } asked || !Dates.IsValid(asked, today) || asked == Wanted)
        {
            return false;
        }

        Wanted = asked;
        return true;
    }

    /// <summary>Puts the month asked for in the screen's address, in place of the one there (no new history entry).</summary>
    public void ShowIn(NavigationManager navigation)
    {
        ArgumentNullException.ThrowIfNull(navigation);
        var address = navigation.GetUriWithQueryParameter(Parameter, Months.Format(Wanted));
        if (address != navigation.Uri)
        {
            navigation.NavigateTo(address, replace: true);
        }
    }

    /// <summary>Loads the month asked for into <paramref name="loads"/> (D29's rules: <see cref="Loads{T}"/>).</summary>
    /// <param name="loads">The screen's data.</param>
    /// <param name="load">Loads a month (its first day).</param>
    /// <param name="monthOf">The month a loaded answer is for.</param>
    public async Task LoadAsync<T>(Loads<T> loads, Func<DateOnly, Task<ApiResult<T>>> load, Func<T, DateOnly> monthOf)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(loads);
        ArgumentNullException.ThrowIfNull(load);
        ArgumentNullException.ThrowIfNull(monthOf);
        var asked = Wanted;
        if (!await loads.LoadAsync(() => load(asked)) && loads.Value is { } current)
        {
            Wanted = monthOf(current);
        }
    }
}
