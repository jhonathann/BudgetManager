namespace BudgetManager.Ui.Shell;

/// <summary>
/// Something asked from outside the screens: «Nuevo movimiento» (#126, the Android app's widget and its icon's shortcut)
/// or a pairing link (#122, a scanned QR). Android hands it over before the screens exist (the app may be starting) or
/// while they show, from any thread; it is kept until the screens take it, or the app leaves the front
/// (<see cref="Drop"/>). One for the app; asked again before it is taken, the last one counts.
/// </summary>
/// <typeparam name="T">What is asked for.</typeparam>
public abstract class OutsideRequest<T>
    where T : class
{
    private T? _pending;

    /// <summary>Raised when it is asked, for screens already showing (on the thread that asked).</summary>
    public event Action? Asked;

    /// <summary>Raised when the app leaves the front, for an ask the screens took but haven't acted on yet.</summary>
    public event Action? Dropped;

    /// <summary>Whether it was asked and not taken yet (it stays).</summary>
    public bool Waiting => Volatile.Read(ref _pending) is not null;

    /// <summary>
    /// Forgets the screens listening so far (#142): the app's window was made again, and the closed window's screens,
    /// if still in memory, would take what is asked in a window no longer shown. Only screens that start listening after
    /// this take it. A request already asked is kept.
    /// </summary>
    public void ForgetScreens()
    {
        Asked = null;
        Dropped = null;
    }

    /// <summary>Forgets a request not acted on yet: the app left the front.</summary>
    public void Drop()
    {
        Interlocked.Exchange(ref _pending, null);
        Dropped?.Invoke();
    }

    protected void Put(T request)
    {
        Interlocked.Exchange(ref _pending, request);
        Asked?.Invoke();
    }

    /// <summary>What was asked since it was last taken, if anything; taken either way.</summary>
    protected T? TakePending() => Interlocked.Exchange(ref _pending, null);
}
