namespace BudgetManager.Ui.Capture;

/// <summary>
/// What the phone lets Teddy capture (D7, #111): the Android app reads notifications once the user gives it access;
/// the web app captures nothing (<see cref="Available"/> false).
/// </summary>
public interface ICaptureDevice
{
    /// <summary>Whether this app can capture notifications at all (the Android app).</summary>
    bool Available { get; }

    /// <summary>Whether the user gave it access to the phone's notifications.</summary>
    bool HasAccess { get; }

    /// <summary>Opens the phone's setting where that access is given.</summary>
    void AskForAccess();
}

/// <summary>The web app's: it captures nothing.</summary>
public sealed class NoCaptureDevice : ICaptureDevice
{
    public bool Available => false;

    public bool HasAccess => false;

    public void AskForAccess()
    {
        // Nothing to give: the screen says capture is in the Android app.
    }
}
