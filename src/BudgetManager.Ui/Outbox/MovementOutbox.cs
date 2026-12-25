using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using BudgetManager.Contracts;
using BudgetManager.Contracts.Movements;

namespace BudgetManager.Ui.Outbox;

/// <summary>
/// The device's outbox (D6, #110): new movements kept while the server couldn't be reached, oldest first, until
/// <see cref="OutboxSender"/> sends them. One for the device (every screen container sees the same queue). Each change
/// is one step in its <see cref="IOutboxStore"/> (the latest queue read, changed, written), so tabs sharing a store
/// don't write over each other; <see cref="Queue"/> is the queue as last read. A queue this app can't read is shown
/// as empty and never written over; a store that fails changes nothing.
/// </summary>
public sealed class MovementOutbox(IOutboxStore store) : IDisposable
{
    private const int Format = 1;

    private readonly SemaphoreSlim _turn = new(1, 1); // this process's changes, one at a time (the store spans tabs)
    private readonly SemaphoreSlim _sending = new(1, 1);
    private IReadOnlyList<QueuedMovement> _queue = [];
    private Guid? _sendingNow;
    private int _watching;

    /// <summary>The queue changed (a movement queued, sent, refused or discarded), or the one being sent did.</summary>
    public event Action? Changed;

    /// <summary>A movement was queued, or put back to be sent: worth sending now.</summary>
    public event Action? SendSoon;

    /// <summary>The platform says the device's connection came back (from any thread): worth sending shortly.</summary>
    public event Action? Reconnected;

    /// <summary>Movements were sent: the screens showing them reload (D29), in every container.</summary>
    public event Action? Sent;

    /// <summary>The queue as last read, oldest first.</summary>
    public IReadOnlyList<QueuedMovement> Queue => _queue;

    /// <summary>The movement being sent right now, if any (it can't be discarded meanwhile).</summary>
    public Guid? SendingNow => _sendingNow;

    /// <summary>Reads the latest queue from the store.</summary>
    public Task LoadAsync() => ChangeAsync(_ => false);

    /// <summary>
    /// Queues a new movement for <paramref name="member"/>, or puts a corrected one back to be sent, where it was; and,
    /// unless <paramref name="sendSoon"/> is false (whoever corrects it sends it now), says it is worth sending. False
    /// when it couldn't be kept: the app keeps no outbox, the store failed, or its queue can't be read.
    /// </summary>
    public async Task<bool> QueueAsync(MovementRequest request, Guid member, DateTimeOffset at, bool sendSoon = true)
    {
        var entry = QueuedMovement.From(request, member, at);
        var queued = await ChangeAsync(queue =>
        {
            var index = queue.FindIndex(q => q.Id == entry.Id);
            if (index >= 0)
            {
                queue[index] = entry with { QueuedAt = queue[index].QueuedAt }; // a correction keeps its place
            }
            else
            {
                queue.Add(entry);
            }

            return true;
        });
        if (queued && sendSoon)
        {
            SendSoon?.Invoke();
        }

        return queued;
    }

    /// <summary>
    /// Puts back a discarded movement as it was (its place by when it was queued, its refusal if any); one still to be
    /// sent is worth sending now.
    /// </summary>
    public async Task<bool> RestoreAsync(QueuedMovement entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var restored = await ChangeAsync(queue =>
        {
            if (queue.Exists(q => q.Id == entry.Id))
            {
                return false;
            }

            var index = queue.FindIndex(q => q.QueuedAt > entry.QueuedAt);
            queue.Insert(index < 0 ? queue.Count : index, entry);
            return true;
        });
        if (restored && entry.Waiting)
        {
            SendSoon?.Invoke();
        }

        return restored;
    }

    /// <summary>Takes a movement out of the queue (sent, or discarded). False when the store failed.</summary>
    public Task<bool> RemoveAsync(Guid id) => ChangeAsync(queue => queue.RemoveAll(q => q.Id == id) > 0);

    /// <summary>
    /// Keeps a movement the server didn't take, with why (and, refused, the answer it got), so it waits to be corrected,
    /// when it can be, or discarded.
    /// </summary>
    public Task<bool> ParkAsync(Guid id, ParkReason reason, Shell.ApiResult? answer = null) =>
        Update(id, q => q with { Parked = reason, RefusedStatus = (int?)answer?.Status, RefusedField = answer?.Field });

    /// <summary>Counts a send the server answered with an error. False when the store failed.</summary>
    public Task<bool> FailedAsync(Guid id) => Update(id, q => q with { Failures = q.Failures + 1 });

    /// <summary>
    /// Empties the queue (the device is no longer paired: signed out, or refused; D6), and says how many it held; null
    /// when the store failed.
    /// </summary>
    public async Task<int?> ClearAsync()
    {
        var had = 0;
        var cleared = await ChangeAsync(queue =>
        {
            had = queue.Count;
            queue.Clear();
            return had > 0;
        });
        return cleared ? had : null;
    }

    /// <summary>
    /// Has the store say when the device's connection comes back (the browser's online event, Android's connectivity):
    /// <see cref="Reconnected"/>. Once; if the store can't, sending still follows the waits and the app's return to the
    /// front.
    /// </summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Watching is a shortcut: whatever the platform throws, the waits and the app's return still send (D6).")]
    public async Task WatchConnectionAsync()
    {
        if (Interlocked.Exchange(ref _watching, 1) == 1)
        {
            return;
        }

        try
        {
            await store.WatchConnectionAsync(() => Reconnected?.Invoke());
        }
        catch (Exception)
        {
            // Not watched: nothing else changes.
        }
    }

    /// <summary>Tells every container that movements were sent (the sender's).</summary>
    public void ReportSent() => Sent?.Invoke();

    /// <summary>Notes the movement being sent, null for none (the sender's).</summary>
    public void SendingNowIs(Guid? id)
    {
        _sendingNow = id;
        Changed?.Invoke();
    }

    /// <summary>Runs <paramref name="send"/> holding the device's turn to send (this process's, and the store's across tabs).</summary>
    public async Task<bool> TrySendTurnAsync(Func<Task> send)
    {
        ArgumentNullException.ThrowIfNull(send);
        if (!await _sending.WaitAsync(0))
        {
            return false;
        }

        try
        {
            return await store.TrySendTurnAsync(send);
        }
        finally
        {
            _sending.Release();
        }
    }

    public void Dispose()
    {
        _turn.Dispose();
        _sending.Dispose();
    }

    private Task<bool> Update(Guid id, Func<QueuedMovement, QueuedMovement> update) =>
        ChangeAsync(queue =>
        {
            var index = queue.FindIndex(q => q.Id == id);
            if (index < 0)
            {
                return false;
            }

            queue[index] = update(queue[index]);
            return true;
        });

    /// <summary>
    /// One step in the store: the latest queue, changed by <paramref name="change"/> (true: write it). False when the
    /// store failed or its queue can't be read (then nothing is written).
    /// </summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A store's failure, whatever its platform throws, must not take the app down: it keeps nothing (D6).")]
    private async Task<bool> ChangeAsync(Func<List<QueuedMovement>, bool> change)
    {
        await _turn.WaitAsync();
        List<QueuedMovement>? current = null; // the latest queue read, as changed; null: not this app's
        try
        {
            await store.ChangeAsync(latest =>
            {
                current = Parse(latest);
                return current is not null && change(current) ? JsonSerializer.Serialize(new Stored(Format, current), ContractJson.Options) : null;
            });
            _queue = current ?? []; // one it can't read shows as empty, and is never written over
        }
        catch (Exception)
        {
            return false;
        }
        finally
        {
            _turn.Release();
        }

        Changed?.Invoke();
        return current is not null;
    }

    /// <summary>The queue in a stored text (none: empty), or null when it isn't one this app wrote.</summary>
    private static List<QueuedMovement>? Parse(string? text)
    {
        if (text is null)
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<Stored>(text, ContractJson.Options) is { Version: Format, Movements: { } movements }
                && movements.TrueForAll(m => m is { Complete: true })
                ? movements
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private sealed record Stored(int Version, List<QueuedMovement>? Movements);
}
