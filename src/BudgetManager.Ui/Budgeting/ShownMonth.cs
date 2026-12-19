using BudgetManager.Contracts.Budgeting;
using BudgetManager.Ui.Shell;

namespace BudgetManager.Ui.Budgeting;

/// <summary>
/// The month a budgeting screen shows (Ingresos, Presupuesto): the one asked for last, which the arrows move from
/// (<see cref="MonthArrows"/>), and how it loads. When the newest load fails with a month on screen, what is asked for
/// goes back to that month, so the arrows move from the month shown.
/// </summary>
/// <param name="today">The device's date: the screen starts on its month.</param>
public sealed class ShownMonth(DateOnly today)
{
    /// <summary>The month asked for last (its first day).</summary>
    public DateOnly Wanted { get; private set; } = Months.Of(today);

    public void Go(int months) => Wanted = Wanted.AddMonths(months);

    public void GoTo(DateOnly date) => Wanted = Months.Of(date);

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
