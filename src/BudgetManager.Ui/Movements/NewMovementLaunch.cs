namespace BudgetManager.Ui.Movements;

/// <summary>
/// «Nuevo movimiento» asked from outside the screens (#126: the Android app's home-screen widget and its icon's
/// shortcut). Android hands it over before the screens exist (the app may be starting) or while they show, from any
/// thread; it is kept until the signed-in screens take it (NewMovementFromOutside, which says what then happens), or
/// the app leaves the front (<see cref="Drop"/>). One for the app; asked twice before it is taken, it is still one form.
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

    /// <summary>
    /// The app's window was made again (#142): Android closes it on Back while the app lives on, and the closed
    /// window's screens are never disposed, so they would still take what is asked (in a window no longer shown). From
    /// now on only the new window's screens, which start listening after this, take it.
    /// </summary>
    public void NewWindow()
    {
        Asked = null;
        Dropped = null;
    }

    /// <summary>Raised when the app leaves the front, for an ask the screens took but haven't acted on yet.</summary>
    public event Action? Dropped;

    /// <summary>Forgets a request not acted on yet: the app left the front.</summary>
    public void Drop()
    {
        Interlocked.Exchange(ref _pending, 0);
        Dropped?.Invoke();
    }
}
