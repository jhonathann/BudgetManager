using System.Net;
using BudgetManager.Contracts.Movements;
using BudgetManager.Ui.Auth;
using BudgetManager.Ui.Movements;
using BudgetManager.Ui.Shell;

namespace BudgetManager.Ui.Outbox;

/// <summary>
/// Sends the outbox's movements (D6, #110): the oldest first, one at a time for the device. It tries when started (the
/// device signed in), when a movement is queued or the connection comes back, when the app returns to the front, and
/// after each failure on a growing wait (30 s, 1, 2, 4, 8 and then every 15 minutes). For each movement:
/// <list type="bullet">
/// <item>saved, or saved before (its id is the app's: a resend saves nothing new, and a 409 at the id means it was saved
/// and edited since): taken out;</item>
/// <item>no answer, a server error, or the sign-in not working: kept, and the sending stops until the next try;</item>
/// <item>refused (a rubro archived meanwhile, say), or logged by someone else on this device: kept with why, not sent
/// again: it waits to be corrected or discarded (the movements' screen offers both).</item>
/// </list>
/// After a send that took something out, <see cref="Sent"/> tells the screens to reload (D29).
/// </summary>
public sealed class OutboxSender(MovementOutbox outbox, ApiClient api, DeviceSession session, AppFocus focus, TimeProvider time) : IDisposable
{
    private const string MovementsPath = "api/movements";

    private static readonly TimeSpan[] Waits =
        [TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(4), TimeSpan.FromMinutes(8), TimeSpan.FromMinutes(15)];

    private ITimer? _retry;
    private int _failures;
    private bool _sent;
    private bool _started;
    private bool _disposed;

    /// <summary>Movements were sent: the screens showing them reload.</summary>
    public event Action? Sent;

    /// <summary>Starts sending (once the device is signed in); later calls do nothing.</summary>
    public Task StartAsync()
    {
        if (_started)
        {
            return Task.CompletedTask;
        }

        _started = true;
        outbox.SendSoon += OnSendSoon;
        focus.Returned += OnSendSoon;
        return SendAsync();
    }

    /// <summary>
    /// Sends what is waiting, unless a send is already under way on the device (it carries on with what is queued
    /// meanwhile).
    /// </summary>
    public async Task SendAsync()
    {
        if (_disposed || !await outbox.Sending.WaitAsync(0))
        {
            return;
        }

        _sent = false;
        try
        {
            await outbox.LoadAsync();
            while (!_disposed && outbox.Queue.FirstOrDefault(q => q.Waiting) is { } next)
            {
                if (session.Me is not { } me)
                {
                    break; // not signed in: nothing can be sent yet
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
            outbox.Sending.Release();
            if (_sent)
            {
                Sent?.Invoke();
            }
        }
    }

    public void Dispose()
    {
        _disposed = true;
        outbox.SendSoon -= OnSendSoon;
        focus.Returned -= OnSendSoon;
        _retry?.Dispose();
    }

    /// <summary>
    /// Sends one movement and keeps its outcome; false to stop for now (no answer, or the outcome couldn't be kept on
    /// the device: what is queued is tried again later).
    /// </summary>
    private async Task<bool> SendOneAsync(QueuedMovement next, Guid me)
    {
        if (next.MemberId != me)
        {
            return await outbox.RefuseAsync(next.Id, "Lo registró otra persona en este dispositivo.");
        }

        var result = await api.PostAsync<MovementResponse>(MovementsPath, next.Request);
        switch (Outcome(result))
        {
            case Sending.Done:
                if (!await outbox.RemoveAsync(next.Id))
                {
                    return false;
                }

                (_sent, _failures) = (true, 0);
                return true;
            case Sending.Refused:
                return await outbox.RefuseAsync(next.Id, Refusal.Explain(result, MovementLabels.AddTexts).Message);
            default:
                return false;
        }
    }

    /// <summary>What a send's answer means for the queued movement.</summary>
    internal static Sending Outcome(ApiResult result) => result switch
    {
        { Succeeded: true } => Sending.Done,
        { Status: HttpStatusCode.Conflict, Field: var field } when field == MovementLabels.IdField => Sending.Done,
        { Unanswered: true } => Sending.Retry,
        { Status: HttpStatusCode.Unauthorized or HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests } => Sending.Retry,
        _ => Sending.Refused,
    };

    private void OnSendSoon()
    {
        _retry?.Dispose();
        _retry = null;
        _ = SendAsync();
    }

    private void RetryLater()
    {
        var wait = Waits[Math.Min(_failures, Waits.Length - 1)];
        _failures++;
        _retry?.Dispose();
        _retry = time.CreateTimer(_ => _ = SendAsync(), null, wait, Timeout.InfiniteTimeSpan);
    }

    internal enum Sending
    {
        Done,
        Retry,
        Refused,
    }
}
