namespace BudgetManager.Ui.Capture;

/// <summary>
/// Where the phone keeps what it captured (D7: only on the phone, in the app's private storage), as one text changed
/// in one step.
/// </summary>
public interface ICaptureStore
{
    /// <summary>
    /// Reads the latest text (null: none written yet) and when it was written, gives them to <paramref name="change"/>,
    /// writes what that returns (null: nothing to write), one change at a time, and returns the text as it then stands.
    /// A failure of the phone's storage throws <see cref="IOException"/>.
    /// </summary>
    Task<string?> ChangeAsync(Func<string?, DateTimeOffset?, string?> change);
}

/// <summary>The web app's: nothing to capture, so nothing kept.</summary>
public sealed class NoCaptureStore : ICaptureStore
{
    public Task<string?> ChangeAsync(Func<string?, DateTimeOffset?, string?> change) => Task.FromResult<string?>(null);
}
