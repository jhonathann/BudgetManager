namespace BudgetManager.Ui.Movements;

/// <summary>
/// The phone's "+" (#91): asks Movimientos to open "Nuevo movimiento". The button asks, then goes to Movimientos; the
/// screen takes the request once it has loaded what the form needs, whether it was already open (<see cref="Asked"/>) or
/// opens because of it. A request is taken once.
/// </summary>
public sealed class AddMovementRequest
{
    private bool _pending;

    /// <summary>Raised when "+" is pressed, for a Movimientos already on screen.</summary>
    public event Action? Asked;

    public void Ask()
    {
        _pending = true;
        Asked?.Invoke();
    }

    /// <summary>Whether a request is waiting; it is taken, so it opens the form once.</summary>
    public bool Take()
    {
        var pending = _pending;
        _pending = false;
        return pending;
    }
}
