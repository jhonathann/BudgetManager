using System.Text.Json;
using BudgetManager.Contracts;
using BudgetManager.Contracts.Movements;

namespace BudgetManager.Ui.Outbox;

/// <summary>
/// The device's outbox (D6, #110): new movements kept while the server couldn't be reached, in the order they were
/// logged, until <see cref="OutboxSender"/> sends them. One for the device (every screen container sees the same queue),
/// kept in its <see cref="IOutboxStore"/> after every change. A queue it can't read is left as it is: nothing is queued
/// over it, so what it holds isn't written over.
/// </summary>
public sealed class MovementOutbox(IOutboxStore store) : IDisposable
{
    private const int Format = 1;

    private readonly SemaphoreSlim _turn = new(1, 1); // one change at a time: read, change, write
    private List<QueuedMovement>? _queue;
    private bool _unreadable;

    /// <summary>One send at a time, for the device (<see cref="OutboxSender"/>).</summary>
    internal SemaphoreSlim Sending { get; } = new(1, 1);

    /// <summary>The queue changed (a movement queued, sent, refused or discarded).</summary>
    public event Action? Changed;

    /// <summary>A movement was queued, or the connection came back: worth sending now.</summary>
    public event Action? SendSoon;

    /// <summary>The queue, oldest first (empty until <see cref="LoadAsync"/>).</summary>
    public IReadOnlyList<QueuedMovement> Queue => _queue ?? [];

    /// <summary>Reads the queue from the store, once.</summary>
    public async Task LoadAsync()
    {
        await _turn.WaitAsync();
        try
        {
            await EnsureLoadedAsync();
        }
        finally
        {
            _turn.Release();
        }
    }

    /// <summary>
    /// Queues a new movement (or replaces the queued one with its id, as when a refused one is corrected), for
    /// <paramref name="member"/>. False when it couldn't be kept: the app keeps no outbox, the store failed, or the queue
    /// it has can't be read.
    /// </summary>
    public async Task<bool> QueueAsync(MovementRequest request, Guid member, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(request);
        var queued = await ChangeAsync(queue =>
        {
            var entry = new QueuedMovement(request, member, at);
            var index = queue.FindIndex(q => q.Id == entry.Id);
            if (index >= 0)
            {
                queue[index] = entry with { QueuedAt = queue[index].QueuedAt }; // a correction keeps its place
            }
            else
            {
                queue.Add(entry);
            }
        });
        if (queued)
        {
            SendSoon?.Invoke();
        }

        return queued;
    }

    /// <summary>Takes a movement out of the queue (sent, or discarded). False when the store failed.</summary>
    public Task<bool> RemoveAsync(Guid id) => ChangeAsync(queue => queue.RemoveAll(q => q.Id == id));

    /// <summary>Keeps a refused movement with why, so it waits to be corrected or discarded. False when the store failed.</summary>
    public Task<bool> RefuseAsync(Guid id, string problem) =>
        ChangeAsync(queue =>
        {
            var index = queue.FindIndex(q => q.Id == id);
            if (index >= 0)
            {
                queue[index] = queue[index] with { Problem = problem };
            }
        });

    /// <summary>The connection came back (the platform says so): worth sending now.</summary>
    public void ConnectionBack() => SendSoon?.Invoke();

    private async Task<bool> ChangeAsync(Action<List<QueuedMovement>> change)
    {
        await _turn.WaitAsync();
        try
        {
            await EnsureLoadedAsync();
            if (_unreadable)
            {
                return false;
            }

            var changed = new List<QueuedMovement>(_queue!);
            change(changed);
            try
            {
                await store.WriteAsync(JsonSerializer.Serialize(new Stored(Format, changed), ContractJson.Options));
            }
            catch (IOException)
            {
                return false; // kept as it was
            }

            _queue = changed;
        }
        finally
        {
            _turn.Release();
        }

        Changed?.Invoke();
        return true;
    }

    private async Task EnsureLoadedAsync()
    {
        if (_queue is not null)
        {
            return;
        }

        try
        {
            var text = await store.ReadAsync();
            var stored = text is null ? null : JsonSerializer.Deserialize<Stored>(text, ContractJson.Options);
            _queue = text is null ? [] : stored is { Version: Format, Movements: { } movements } ? [.. movements] : throw new JsonException("Not a queue this app wrote.");
        }
        catch (Exception e) when (e is IOException or JsonException)
        {
            (_queue, _unreadable) = ([], true); // shown as empty; never written over
        }
    }

    public void Dispose()
    {
        _turn.Dispose();
        Sending.Dispose();
    }

    private sealed record Stored(int Version, List<QueuedMovement>? Movements);
}
