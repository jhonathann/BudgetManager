using System.Diagnostics.CodeAnalysis;
using System.Net;
using BudgetManager.Contracts.Movements;
using BudgetManager.Ui.Auth;
using BudgetManager.Ui.Movements;
using BudgetManager.Ui.Shell;

namespace BudgetManager.Ui.Outbox;

/// <summary>
/// Sends new movements, and the outbox's (D6, #110), with one set of rules for what each answer means:
/// <list type="bullet">
/// <item>saved, or saved before with the same values (its id is the app's): done, taken out of the queue;</item>
/// <item>no answer, the sign-in not working, or the server out of reach behind its proxy (502, 503, 504): kept, and
/// the sending stops until the next try;</item>
/// <item>another server error, or a 403, 404, 408 or 429 (not answers the API gives a new movement: a proxy's, say):
/// kept, counted, and after five in a row it waits as not taken, so the rest is sent;</item>
/// <item>a 409 at its id: saved before with other values; it waits, saying so, to be discarded;</item>
/// <item>refused (a rubro archived meanwhile, say): it waits with why, to be corrected or discarded;</item>
/// <item>logged by someone else on this device: it isn't sent; it waits to be discarded.</item>
/// </list>
/// A form's new movement (<see cref="AddAsync"/>) is kept when it gets no answer at all, and a correction follows the
/// same rules. The queue is sent once signed in, when a movement is queued, when the app returns to the front, and after
/// a failure on a growing wait (30 s, 1, 2, 4, 8 and then every 15 minutes), and shortly after the connection comes back
/// (<see cref="AppConnection"/>; the waits then start over, and a send it finds under way that then gets no answer is
/// tried again as shortly): the oldest first, one at a time for the
/// device, read again before each (so one discarded meanwhile isn't sent; nothing is sent when it can't be read). A send that finds another under way (another
/// tab's) tries again shortly.
/// Timed tries run on the screens' own context (in the Android app the timer fires on another thread).
/// </summary>
public sealed class OutboxSender(MovementOutbox outbox, ApiClient api, DeviceSession session, AppFocus focus, AppConnection connection, TimeProvider time) : IDisposable
{
    private const string MovementsPath = "api/movements";

    /// <summary>The sends in a row the server answered with an error before a movement waits as not taken.</summary>
    public const int FailuresToPark = 5;

    private static readonly TimeSpan[] Waits =
        [TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(4), TimeSpan.FromMinutes(8), TimeSpan.FromMinutes(15)];

    /// <summary>
    /// After the connection comes back, the wait before sending: a network is often reported a moment before it carries
    /// requests.
    /// </summary>
    public static readonly TimeSpan Settle = TimeSpan.FromSeconds(3);

    private readonly Lock _timer = new();
    private SynchronizationContext? _context;
    private ITimer? _retry;
    private int _waits;
    private bool _subscribed;
    private bool _sent;
    private bool _disposed;
    private bool _sendingQueue; // under the timer's lock: a send holds the turn
    private bool _backWhileSending; // under the timer's lock: the connection came back during that send

    /// <summary>Sends the queue (the device signed in); listens for what should send it again, once.</summary>
    public Task StartAsync()
    {
        if (!_subscribed)
        {
            (_subscribed, _context) = (true, SynchronizationContext.Current);
            outbox.SendSoon += OnSendSoon;
            focus.Returned += OnSendSoon;
            connection.Back += OnBack;
        }

        return SendAsync();
    }

    /// <summary>
    /// Sends a new movement (or a corrected one, with its id): done, it goes from the queue if it was there; with no
    /// answer at all while still signed in as the same member, it is kept (<see cref="KeptOnDevice"/>); otherwise the
    /// answer, for the form to show. A correction is put back in the queue first, corrected, so a removal the device
    /// can't make leaves it as saved, and the next send or load takes it out.
    /// </summary>
    public async Task<ApiResult> AddAsync(MovementRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var member = session.Me?.MemberId;
        var id = request.Id!.Value;
        await outbox.LoadAsync(); // the queue as it now is (another tab may have cleared it)
        var correcting = outbox.Queue.FirstOrDefault(q => q.Id == id && q.MemberId == member); // only the signed-in member's
        if (correcting is not null)
        {
            await outbox.QueueAsync(request, correcting.MemberId, correcting.QueuedAt, sendSoon: false); // sent just below
        }

        var result = await api.PostAsync<MovementResponse>(MovementsPath, request);
        var outcome = Outcome(result);
        if (correcting is not null && outcome is SendOutcome.Done)
        {
            await outbox.RemoveAsync(id);
        }
        else if (correcting is not null && outcome is SendOutcome.Refused or SendOutcome.SavedBefore)
        {
            await outbox.ParkAsync(id, Reason(outcome), result); // it waits again, saying why
        }

        if (outcome == SendOutcome.Done)
        {
            return result;
        }

        var someoneElses = outbox.Queue.Any(q => q.Id == id && q.MemberId != member); // never taken over by another member
        return result.Status is null && !someoneElses && member is { } who && session.Me?.MemberId == who && await outbox.QueueAsync(request, who, time.GetUtcNow())
            ? new KeptOnDevice()
            : result;
    }

    /// <summary>
    /// Sends what is waiting, unless a send is already under way on the device (it carries on with what is queued
    /// meanwhile). Never throws: a failure is tried again later.
    /// </summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Sending runs on its own (a timer, an event): a failure is tried again later, never taking the app down.")]
    public async Task SendAsync()
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            if (!await outbox.TrySendTurnAsync(SendQueueAsync))
            {
                RetrySoon(); // another send under way (another tab's): what was queued meanwhile isn't left waiting
            }
        }
        catch (Exception)
        {
            RetryLater();
        }
    }

    public void Dispose()
    {
        _disposed = true;
        if (_subscribed)
        {
            outbox.SendSoon -= OnSendSoon;
            focus.Returned -= OnSendSoon;
            connection.Back -= OnBack;
        }

        lock (_timer)
        {
            _retry?.Dispose();
        }
    }

    /// <summary>What an answer means for a movement sent.</summary>
    internal static SendOutcome Outcome(ApiResult result) => result switch
    {
        { Succeeded: true } => SendOutcome.Done,
        { Status: null or HttpStatusCode.Unauthorized or HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout } => SendOutcome.NoAnswer,
        { Status: HttpStatusCode.Conflict, Field: var field } when field == MovementLabels.IdField => SendOutcome.SavedBefore,
        { Unanswered: true } or { Status: HttpStatusCode.Forbidden or HttpStatusCode.NotFound or HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests } => SendOutcome.Failed,
        _ => SendOutcome.Refused,
    };

    // The turn is held: what it notes (the one being sent, whether any was) is this send's alone.
    private async Task SendQueueAsync()
    {
        _sent = false;
        lock (_timer)
        {
            _sendingQueue = true;
        }

        try
        {
            while (!_disposed)
            {
                if (!await outbox.LoadAsync())
                {
                    RetryLater(); // the queue as it now is couldn't be read: nothing is sent from an older copy
                    return;
                }

                if (outbox.Queue.FirstOrDefault(q => q.Waiting) is not { } next)
                {
                    return;
                }

                if (session.Me is not { } me)
                {
                    return; // not signed in: signing in starts it again
                }

                if (!await SendOneAsync(next, me.MemberId))
                {
                    RetryLater();
                    return;
                }
            }
        }
        finally
        {
            lock (_timer)
            {
                (_sendingQueue, _backWhileSending) = (false, false);
            }

            outbox.SendingNowIs(null);
            if (_sent)
            {
                outbox.ReportSent();
            }
        }
    }

    /// <summary>
    /// Sends one movement and keeps what its answer means; false to stop for now (no answer, an error not yet counted
    /// out, or the outcome couldn't be kept on the device: what is queued is tried again later).
    /// </summary>
    private async Task<bool> SendOneAsync(QueuedMovement next, Guid me)
    {
        if (next.MemberId != me)
        {
            return await outbox.ParkAsync(next.Id, ParkReason.LoggedByOther);
        }

        outbox.SendingNowIs(next.Id);
        var result = await api.PostAsync<MovementResponse>(MovementsPath, next.Request);
        var outcome = Outcome(result);
        if (outcome == SendOutcome.Done)
        {
            var removed = await outbox.RemoveAsync(next.Id);
            (_sent, _waits) = removed ? (true, 0) : (_sent, _waits);
            return removed;
        }

        if (outcome == SendOutcome.Failed && next.Failures + 1 < FailuresToPark)
        {
            await outbox.FailedAsync(next.Id);
            return false;
        }

        return outcome != SendOutcome.NoAnswer && await outbox.ParkAsync(next.Id, Reason(outcome), result);
    }

    // Why a movement waits, by what its send's answer meant.
    private static ParkReason Reason(SendOutcome outcome) => outcome switch
    {
        SendOutcome.SavedBefore => ParkReason.SavedBefore,
        SendOutcome.Failed => ParkReason.NotTaken,
        _ => ParkReason.Refused,
    };

    private void OnSendSoon()
    {
        lock (_timer)
        {
            _retry?.Dispose();
            _retry = null;
        }

        _ = SendAsync();
    }

    // The connection came back: the waits start over, and the queue is sent once it has settled. A send under way (its
    // request perhaps lost with the old network) that then gets no answer is tried again as shortly.
    private void OnBack()
    {
        lock (_timer)
        {
            _waits = 0;
            _backWhileSending = _sendingQueue;
            Schedule(Settle);
        }
    }

    // A short wait, without counting it as a failure; one already set stays.
    private void RetrySoon()
    {
        lock (_timer)
        {
            if (_retry is null)
            {
                Schedule(Waits[0]);
            }
        }
    }

    private void RetryLater()
    {
        lock (_timer)
        {
            if (_backWhileSending)
            {
                _backWhileSending = false;
                Schedule(Settle);
                return;
            }

            Schedule(Waits[Math.Min(_waits, Waits.Length - 1)]);
            _waits++;
        }
    }

    // The next try, in place of the one set (under the timer's lock).
    private void Schedule(TimeSpan wait)
    {
        _retry?.Dispose();
        _retry = time.CreateTimer(_ => OnTimer(), null, wait, Timeout.InfiniteTimeSpan);
    }

    // On the screens' context when there is one (the Android app's timer fires on another thread).
    private void OnTimer()
    {
        lock (_timer)
        {
            _retry = null; // fired (a one-shot timer holds nothing more): the next wait can be set
        }

        if (_context is { } context)
        {
            context.Post(_ => _ = SendAsync(), null);
        }
        else
        {
            _ = SendAsync();
        }
    }

    internal enum SendOutcome
    {
        Done,
        NoAnswer,
        SavedBefore,
        Failed,
        Refused,
    }
}
