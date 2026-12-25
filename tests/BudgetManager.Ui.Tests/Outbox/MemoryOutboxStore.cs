using BudgetManager.Ui.Outbox;

namespace BudgetManager.Ui.Tests.Outbox;

/// <summary>
/// A device's outbox store, in memory: one text, changed in one step under its lock (as a shared store does for every
/// tab), and one sender at a time; one that says when the connection comes back, when told to; and a store that fails when asked to (as a platform's would, or with an IOException).
/// </summary>
internal sealed class MemoryOutboxStore : IOutboxStore, IDisposable
{
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly SemaphoreSlim _sending = new(1, 1);

    public string? Text { get; set; }

    public int Writes { get; private set; }

    /// <summary>Thrown by the next changes (a read or a write failing).</summary>
    public Exception? Fails { get; set; }

    /// <summary>Thrown only when something is to be written (a store that reads but can't write).</summary>
    public bool WriteFails { get; set; }

    /// <summary>Writes that still work before every later one fails (null: no limit).</summary>
    public int? WritesLeft { get; set; }

    public async Task<string?> ChangeAsync(Func<string?, string?> change)
    {
        await _lock.WaitAsync();
        try
        {
            if (Fails is not null)
            {
                throw Fails;
            }

            if (change(Text) is { } written)
            {
                if (WriteFails || WritesLeft is <= 0)
                {
                    throw new IOException("Storage full");
                }

                WritesLeft--;

                (Text, Writes) = (written, Writes + 1);
            }

            return Text;
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task<bool> TrySendTurnAsync(Func<Task> send)
    {
        if (!await _sending.WaitAsync(0))
        {
            return false;
        }

        try
        {
            await send();
            return true;
        }
        finally
        {
            _sending.Release();
        }
    }

    /// <summary>What the store was given to call when the connection comes back (null: not watched yet).</summary>
    public Action? Back { get; private set; }

    /// <summary>How many times it was asked to watch the connection.</summary>
    public int Watches { get; private set; }

    /// <summary>Thrown when asked to watch the connection (a platform that can't).</summary>
    public Exception? WatchFails { get; set; }

    public Task WatchConnectionAsync(Action back)
    {
        Watches++;
        if (WatchFails is not null)
        {
            throw WatchFails;
        }

        Back = back;
        return Task.CompletedTask;
    }

    public void Dispose()
    {
        _lock.Dispose();
        _sending.Dispose();
    }
}
