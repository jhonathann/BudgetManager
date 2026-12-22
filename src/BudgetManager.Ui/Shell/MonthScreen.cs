using BudgetManager.Contracts.Budgeting;
using Microsoft.AspNetCore.Components;

namespace BudgetManager.Ui.Shell;

/// <summary>
/// A screen that shows one month at a time (Inicio, Ingresos, Presupuesto, Movimientos; #91): the month the app shares
/// (<see cref="ShownMonth"/>), kept in the screen's address (<c>?mes=2026-10</c>) so a reload or a link opens it.
/// <list type="bullet">
/// <item>It loads when it opens and when the address names another month, and puts the month back in the address after
/// each load (also after its own link was tapped without one).</item>
/// <item>It catches up (<see cref="Behind"/>): following the date, a screen showing a month that is no longer the current
/// one (left open past the end of the month) loads the current one as soon as it is used again: its link, coming back
/// to it, "Actualizar", the app coming back to the front, and, on Movimientos, "+". Until then, the arrows move from the
/// month it shows (<see cref="ArrowsFrom"/>).</item>
/// <item>When the newest load fails, a month that was picked goes back to the month shown, so the arrows move from it;
/// following the date, nothing is picked (the next load tries the current month again).</item>
/// <item>A screen that was left changes nothing: not the month shared, not the next screen's address.</item>
/// </list>
/// A screen says how it loads a month (<see cref="LoadMonthAsync"/>, through <see cref="LoadAsync"/>) and reloads with
/// <see cref="ReloadAsync"/>. One that overrides <see cref="OnParametersSetAsync"/> or <see cref="Dispose(bool)"/> calls
/// the base's (Movimientos does, for "+").
/// </summary>
public abstract class MonthScreen : ComponentBase, IDisposable
{
    private bool _opened;
    private bool _left;
    private DateOnly? _shown;

    [Inject]
    protected ShownMonth Month { get; set; } = null!;

    [Inject]
    private NavigationManager Navigation { get; set; } = null!;

    /// <summary>The month in the address (<c>?mes=2026-10</c>).</summary>
    [SupplyParameterFromQuery(Name = ShownMonth.Parameter)]
    public string? MonthInAddress { get; set; }

    /// <summary>Whether the screen is still on view (not left).</summary>
    protected bool OnView => !_left;

    /// <summary>Following the date, the screen shows a month that is no longer the current one: it should load again.</summary>
    protected bool Behind => Month.Following && _shown is { } shown && shown != Month.Wanted;

    /// <summary>The month the arrows move from: the one asked for last, or, while <see cref="Behind"/>, the one shown.</summary>
    protected DateOnly ArrowsFrom => Behind ? _shown!.Value : Month.Wanted;

    protected override async Task OnParametersSetAsync()
    {
        var asked = Month.FollowAddress(MonthInAddress);
        if (!_opened || asked || Behind)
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

    /// <summary>The arrows: that many months (-1 or +1) from <see cref="ArrowsFrom"/>. Nothing once the screen was left.</summary>
    protected Task GoAsync(int months) => GoToAsync(ArrowsFrom.AddMonths(months));

    /// <summary>The month of <paramref name="date"/> (a saved entry's). Nothing once the screen was left.</summary>
    protected Task GoToAsync(DateOnly date)
    {
        if (_left)
        {
            return Task.CompletedTask;
        }

        Month.GoTo(date);
        return ReloadAsync();
    }

    /// <summary>Loads the month asked for (<see cref="ShownMonth.Wanted"/>), through <see cref="LoadAsync"/>. The base
    /// calls it; a screen reloads with <see cref="ReloadAsync"/>, which also keeps the address.</summary>
    protected abstract Task LoadMonthAsync();

    /// <summary>
    /// Loads the month asked for into <paramref name="loads"/> (D29's rules: <see cref="Loads{T}"/>), and notes the month
    /// shown. When this load, the newest, fails with a month on screen and a month was picked, the pick goes back to the
    /// month shown, while the screen is on view.
    /// </summary>
    /// <param name="loads">The screen's data.</param>
    /// <param name="load">Loads a month (its first day).</param>
    /// <param name="monthOf">The month a loaded answer is for.</param>
    protected async Task LoadAsync<T>(Loads<T> loads, Func<DateOnly, Task<ApiResult<T>>> load, Func<T, DateOnly> monthOf)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(loads);
        ArgumentNullException.ThrowIfNull(load);
        ArgumentNullException.ThrowIfNull(monthOf);
        var asked = Month.Wanted;
        var picked = !Month.Following;
        var newest = await loads.LoadAsync(() => load(asked));
        if (loads.Value is not { } current)
        {
            return;
        }

        _shown = monthOf(current);
        if (!newest && picked && !_left)
        {
            Month.GoTo(_shown.Value);
        }
    }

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
