namespace BudgetManager.Ui.Movements;

/// <summary>
/// «Nuevo movimiento» asked from outside the screens (#126: the Android app's home-screen widget and its icon's
/// shortcut). Android hands it over before the screens exist (the app may be starting) or while they show, from any
/// thread; it is kept until the signed-in screens take it (MainLayout), and then it is the same as the + button
/// (<see cref="NewMovementShortcut"/>), unless a dialog is open: what is open stays, and the request is dropped. Leaving
/// the app drops it too (<see cref="Drop"/>), so it never opens the form later out of nowhere. One for the app; asked
/// twice before it is taken, it is still one form.
/// </summary>
public sealed class NewMovementLaunch
{
    private int _pending;

    /// <summary>Raised when it is asked, for screens already showing (on the thread that asked).</summary>
    public event Action? Asked;

    public void Ask()
    {
        Interlocked.Exchange(ref _pending, 1);
        Asked?.Invoke();
    }

    /// <summary>Whether it was asked since it was last taken; taken either way.</summary>
    public bool Take() => Interlocked.Exchange(ref _pending, 0) == 1;

    /// <summary>Forgets a request not taken yet (the app left the front).</summary>
    public void Drop() => Interlocked.Exchange(ref _pending, 0);
}
