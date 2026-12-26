namespace BudgetManager.Ui.Capture;

/// <summary>
/// Where the phone keeps what it captured (D7: only on the phone, in the app's private storage), as one text changed
/// in one step.
/// </summary>
public interface ICaptureStore
{
    /// <summary>
    /// Reads the latest text (null: none written yet), gives it to <paramref name="change"/>, writes what that returns
    /// (null: nothing to write), one change at a time, and returns the text as it then stands.
    /// </summary>
    Task<string?> ChangeAsync(Func<string?, string?> change);
}
