namespace BudgetManager.Ui.Outbox;

/// <summary>
/// Where a device keeps its outbox (D6, #110): one text, the whole queue (<see cref="MovementOutbox"/> writes and reads
/// its format). One for the device; in a browser every tab holds one, so they share a lock across tabs.
/// A failure throws <see cref="IOException"/> (a store turns its platform's errors into one).
/// </summary>
public interface IOutboxStore
{
    /// <summary>
    /// Changes the queue in one step, under a lock every holder shares (every tab): reads the latest text (null: none
    /// written yet), gives it to <paramref name="change"/>, writes what that returns (null: nothing to write), and
    /// returns the text as it then stands. Written durably when it returns.
    /// </summary>
    Task<string?> ChangeAsync(Func<string?, string?> change);

    /// <summary>Runs <paramref name="send"/> holding the turn to send, one holder at a time; false, not run, when another holds it.</summary>
    Task<bool> TrySendTurnAsync(Func<Task> send);

    /// <summary>
    /// Calls <paramref name="back"/> each time the platform says the device's connection came back (from any thread),
    /// for as long as the app runs. Called once.
    /// </summary>
    Task WatchConnectionAsync(Action back);
}

/// <summary>The store of an app that keeps no outbox: nothing is kept, so a movement that got no answer isn't queued.</summary>
public sealed class NoOutboxStore : IOutboxStore
{
    public Task<string?> ChangeAsync(Func<string?, string?> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        return change(null) is null ? Task.FromResult<string?>(null) : throw new IOException("This app keeps no outbox.");
    }

    public async Task<bool> TrySendTurnAsync(Func<Task> send)
    {
        ArgumentNullException.ThrowIfNull(send);
        await send();
        return true;
    }

    public Task WatchConnectionAsync(Action back) => Task.CompletedTask; // nothing kept, nothing to send
}
