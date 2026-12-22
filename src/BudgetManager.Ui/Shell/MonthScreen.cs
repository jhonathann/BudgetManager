using BudgetManager.Contracts.Budgeting;
using Microsoft.AspNetCore.Components;

namespace BudgetManager.Ui.Shell;

/// <summary>
/// A screen that shows one month at a time (Inicio, Ingresos, Presupuesto, Movimientos; #91): the month the app shares
/// (<see cref="ShownMonth"/>), kept in the screen's address (<c>?mes=2026-10</c>) so a reload or a link opens it. It loads
/// when it opens and when the address names another month, puts the month back in the address after each load (also
/// after its own link was tapped without one), and moves with the arrows or to a saved entry's month. A load that ends
/// after the screen was left changes nothing: not the month shared, not the next screen's address. A screen says only how
/// it loads a month (<see cref="LoadMonthAsync"/>, usually through <see cref="LoadAsync"/>).
/// </summary>
public abstract class MonthScreen : ComponentBase, IDisposable
{
    private bool _opened;
    private bool _left;

    [Inject]
    protected ShownMonth Month { get; set; } = null!;

    [Inject]
    protected NavigationManager Navigation { get; set; } = null!;

    /// <summary>The month in the address (<c>?mes=2026-10</c>).</summary>
    [SupplyParameterFromQuery(Name = ShownMonth.Parameter)]
    public string? MonthInAddress { get; set; }

    protected override async Task OnParametersSetAsync()
    {
        var asked = Month.FollowAddress(MonthInAddress);
        if (!_opened || asked)
        {
            _opened = true;
            await ReloadAsync();
        }
        else
        {
            ShowInAddress(); // the screen's own link has no month: the address gets it back
        }
    }

    /// <summary>Loads the month asked for, then puts it in the address. "Actualizar", "Reintentar" and changes use it.</summary>
    protected async Task ReloadAsync()
    {
        await LoadMonthAsync();
        ShowInAddress();
    }

    /// <summary>The arrows: that many months (-1 or +1).</summary>
    protected Task GoAsync(int months)
    {
        Month.Go(months);
        return ReloadAsync();
    }

    /// <summary>The month of <paramref name="date"/> (a saved entry's).</summary>
    protected Task GoToAsync(DateOnly date)
    {
        Month.GoTo(date);
        return ReloadAsync();
    }

    /// <summary>Loads the month asked for (<see cref="ShownMonth.Wanted"/>).</summary>
    protected abstract Task LoadMonthAsync();

    /// <summary>Loads the month asked for into <paramref name="loads"/> (<see cref="ShownMonth.LoadAsync"/>), as this screen.</summary>
    protected Task LoadAsync<T>(Loads<T> loads, Func<DateOnly, Task<ApiResult<T>>> load, Func<T, DateOnly> monthOf)
        where T : class =>
        Month.LoadAsync(loads, load, monthOf, () => !_left);

    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    /// <summary>The screen is left: what its loads finish with no longer touches the shared month or the address.</summary>
    protected virtual void Dispose(bool disposing) => _left = true;

    // Puts the month asked for in the address, in place of the one there (no new history entry), while on view.
    private void ShowInAddress()
    {
        if (_left)
        {
            return;
        }

        var address = Navigation.GetUriWithQueryParameter(ShownMonth.Parameter, Months.Format(Month.Wanted));
        if (address != Navigation.Uri)
        {
            Navigation.NavigateTo(address, replace: true);
        }
    }
}
