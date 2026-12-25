namespace BudgetManager.Ui.Shell;

/// <summary>
/// What a device remembers between starts so it works offline (D6, #110): small texts by name (who was signed in, the
/// category tree: <c>KeptTree</c>), kept through the session (never while signing out or signed out), not
/// the outbox's queue (that changes under a lock every tab shares: <see cref="Outbox.IOutboxStore"/>). Kept where the
/// app keeps its own data (the browser's localStorage, the Android app's preferences, out of backups), and all of it
/// forgotten when the device signs out or is signed out (<see cref="ForgetAllAsync"/>, the session's). Never throws: remembering is a shortcut, so a read that fails is nothing remembered,
/// and a write that fails is lost.
/// </summary>
public interface IDeviceMemory
{
    /// <summary>What was remembered under <paramref name="name"/>, or null.</summary>
    Task<string?> RecallAsync(string name);

    /// <summary>Remembers <paramref name="text"/> under <paramref name="name"/>.</summary>
    Task RememberAsync(string name, string text);

    /// <summary>Forgets everything it remembers (the device is signed out), whoever remembered it.</summary>
    Task ForgetAllAsync();
}
