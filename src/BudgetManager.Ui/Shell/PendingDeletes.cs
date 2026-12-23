using System.Net;
using MudBlazor;

namespace BudgetManager.Ui.Shell;

/// <summary>
/// Deleting without asking (#91: Movimientos, Ingresos): the entry leaves the list at once (<see cref="Hides"/>), a message
/// offers «Deshacer» for <see cref="UndoTime"/>, and only then is the delete sent. «Deshacer», or leaving the screen
/// meanwhile (<see cref="Dispose"/>), keeps it: nothing was sent. Once the time is up the message goes, as it can't be
/// undone any more. Each delete has its own message, and deletes whose time ends together are sent one after the other,
/// through changes of their own (<see cref="Busy"/> while one is sent), so none is ever skipped. An entry already gone
/// counts as deleted.
/// </summary>
public sealed class PendingDeletes : IDisposable
{
    /// <summary>How long «Deshacer» stays after a delete, before the delete is sent.</summary>
    public static readonly TimeSpan UndoTime = TimeSpan.FromSeconds(6);

    private readonly ISnackbar _snackbar;
    private readonly TimeProvider _time;
    private readonly Action _render;
    private readonly Changes _changes;
    private readonly Dictionary<Guid, (CancellationTokenSource Undo, Snackbar Message)> _waiting = []; // waiting out «Deshacer» or their turn
    private Task _sending = Task.CompletedTask; // the deletes being sent, one after the other
    private bool _left;

    /// <param name="snackbar">Where the messages show.</param>
    /// <param name="time">The app's clock.</param>
    /// <param name="reload">Loads the screen's data again, after a delete.</param>
    /// <param name="render">Redraws the screen (its StateHasChanged); not once the screen is left.</param>
    public PendingDeletes(ISnackbar snackbar, TimeProvider time, Func<Task> reload, Action render)
    {
        (_snackbar, _time) = (snackbar, time);
        _render = () =>
        {
            if (!_left)
            {
                render();
            }
        };
        _changes = new Changes(snackbar, reload, _render);
    }

    /// <summary>Whether a delete is being sent: the screen disables its buttons meanwhile.</summary>
    public bool Busy => _changes.Busy;

    /// <summary>Whether this entry is being deleted, so the list leaves it out.</summary>
    public bool Hides(Guid id) => _waiting.ContainsKey(id);

    /// <summary>Deletes an entry once «Deshacer» has gone, unless undone first.</summary>
    /// <param name="id">The entry.</param>
    /// <param name="message">What the message says («Movimiento eliminado: …»).</param>
    /// <param name="send">Sends the delete.</param>
    /// <param name="texts">What a refused delete says.</param>
    public async Task DeleteAsync(Guid id, string message, Func<Task<ApiResult>> send, ChangeTexts texts)
    {
        ArgumentNullException.ThrowIfNull(send);
        using var undo = new CancellationTokenSource();
        var shown = _snackbar.Add(message, Severity.Normal, config =>
        {
            config.Action = "Deshacer";
            config.ActionColor = Color.Primary;
            config.VisibleStateDuration = (int)UndoTime.TotalMilliseconds;
            config.RequireInteraction = false;
            config.DuplicatesBehavior = SnackbarDuplicatesBehavior.Allow; // two alike deleted: each its own «Deshacer»
            config.OnClick = _ =>
            {
                undo.Cancel();
                return Task.CompletedTask;
            };
        })!; // never null: duplicates are allowed and the text is never empty
        _waiting[id] = (undo, shown);
        try
        {
            await Task.Delay(UndoTime, _time, undo.Token);
        }
        catch (OperationCanceledException)
        {
            _waiting.Remove(id);
            _snackbar.Remove(shown);
            _render(); // it comes back
            return;
        }

        _snackbar.Remove(shown);
        var before = _sending;
        _sending = SendAsync(before, id, send, texts);
        await _sending;
    }

    /// <summary>
    /// Leaving the screen: deletes still within «Deshacer» are kept (nothing was sent), and their messages go now, while
    /// the screen closes (not later, when the app may be clearing every message itself).
    /// </summary>
    public void Dispose()
    {
        _left = true;
        foreach (var (undo, message) in _waiting.Values.ToList())
        {
            _snackbar.Remove(message);
            undo.Cancel();
        }
    }

    // Waits for the deletes sent before, then sends this one. Changes sends one change at a time and skips one asked
    // while another is sent; only deletes are sent through these, each in turn, so none is skipped.
    private async Task SendAsync(Task before, Guid id, Func<Task<ApiResult>> send, ChangeTexts texts)
    {
        await Task.WhenAny(before); // when it ends, whatever happened to it: one failing doesn't hold back the rest
        await _changes.SendAsync(async () =>
        {
            var result = await send();
            return result.Status == HttpStatusCode.NotFound ? result with { Status = HttpStatusCode.NoContent } : result; // already gone: deleted all the same
        }, texts);
        _waiting.Remove(id); // the list was read again: gone, or back if the delete was refused
    }
}
