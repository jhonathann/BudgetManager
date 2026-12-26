using BudgetManager.Ui.Shell;
using Microsoft.AspNetCore.Components;

namespace BudgetManager.Ui.Movements;

/// <summary>
/// The phone's "+" and Inicio's «Nuevo movimiento» (#91): ask Movimientos to open "Nuevo movimiento". The button asks,
/// then goes to Movimientos (<see cref="Open"/>). The
/// screen acts on it as soon as it can: when its first load ends (it opens the form, or drops the ask if nothing loaded),
/// or at once if already on view (the form, unless something is being sent; then, like its own disabled «Nuevo movimiento»
/// button, nothing). Leaving the screen drops it. So an ask is acted on once, or not at all, never later out of nowhere.
/// «Nuevo movimiento» from outside the app (the Android widget and the icon's shortcut, #126) is
/// <see cref="NewMovementLaunch"/>'s, which then calls <see cref="Open"/>, as Ctrl+Enter on a computer does (#135,
/// NewMovementKey).
/// </summary>
public sealed class NewMovementShortcut
{
    private bool _pending;

    /// <summary>Raised when "+" is pressed, for a Movimientos already on view.</summary>
    public event Action? Asked;

    public void Ask()
    {
        _pending = true;
        Asked?.Invoke();
    }

    /// <summary>Asks, then goes to Movimientos unless already there.</summary>
    public void Open(NavigationManager navigation)
    {
        Ask();
        if (!ShellLinks.Movements.IsCurrent(navigation))
        {
            navigation.NavigateTo(ShellLinks.Movements.Href);
        }
    }

    /// <summary>Whether an ask is waiting (it stays).</summary>
    public bool Waiting => _pending;

    /// <summary>Whether an ask is waiting; it is taken either way.</summary>
    public bool Take()
    {
        var pending = _pending;
        _pending = false;
        return pending;
    }
}
