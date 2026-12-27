namespace BudgetManager.Ui.Capture;

/// <summary>
/// What the phone lets Teddy capture (D7, #111): the Android app reads notifications once the user gives it access,
/// and saves a bank's masked samples to the phone's Downloads (#111 part 2); the web app captures nothing
/// (<see cref="Available"/> false).
/// </summary>
public interface ICaptureDevice
{
    /// <summary>Whether this app can capture notifications at all (the Android app).</summary>
    bool Available { get; }

    /// <summary>Whether the user gave it access to the phone's notifications.</summary>
    bool HasAccess { get; }

    /// <summary>Opens the phone's setting where that access is given.</summary>
    void AskForAccess();

    /// <summary>
    /// Saves masked samples to the phone's Downloads folder (#111 part 2), for the user to copy to the PC, the ones it
    /// saved before deleted first (one file at a time there); the file's name as saved, or null when it couldn't.
    /// </summary>
    Task<string?> SaveSamplesAsync(MaskedSamples samples);

    /// <summary>Deletes the samples it saved to Downloads (on a sign-out: nothing outlives it, D7).</summary>
    Task ForgetSamplesAsync();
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

    public Task<string?> SaveSamplesAsync(MaskedSamples samples) => Task.FromResult<string?>(null); // nothing kept to save

    public Task ForgetSamplesAsync() => Task.CompletedTask; // none saved
}
