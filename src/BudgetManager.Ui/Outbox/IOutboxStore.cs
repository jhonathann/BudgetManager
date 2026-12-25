namespace BudgetManager.Ui.Outbox;

/// <summary>
/// Where a device keeps its outbox (D6, #110): one text, the whole queue (<see cref="MovementOutbox"/> writes and reads its
/// format). One for the device. <see cref="WriteAsync"/> is durable when it returns: the form then tells the person the
/// movement is kept. A failure throws.
/// </summary>
public interface IOutboxStore
{
    /// <summary>The queue as last written, or null when nothing was ever written.</summary>
    Task<string?> ReadAsync();

    /// <summary>Replaces the queue.</summary>
    Task WriteAsync(string queue);
}

/// <summary>The store of an app that keeps no outbox: nothing is kept, so a movement that got no answer isn't queued.</summary>
public sealed class NoOutboxStore : IOutboxStore
{
    public Task<string?> ReadAsync() => Task.FromResult<string?>(null);

    public Task WriteAsync(string queue) => throw new IOException("This app keeps no outbox.");
}
