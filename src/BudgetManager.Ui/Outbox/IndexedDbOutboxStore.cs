using System.Runtime.ExceptionServices;
using Microsoft.JSInterop;

namespace BudgetManager.Ui.Outbox;

/// <summary>
/// The web app's outbox store (D6, #110): one IndexedDB entry, which outbox.js keeps for every tab, changing it under a
/// lock they share and letting one send at a time. A failure of the script or the browser's storage (a full disk,
/// storage turned off) is an <see cref="IOException"/>, as the store promises. One for the tab.
/// </summary>
public sealed class IndexedDbOutboxStore(IJSRuntime js) : IOutboxStore, IAsyncDisposable
{
    public const string Module = "./_content/BudgetManager.Ui/outbox.js";

    private IJSObjectReference? _module;

    public async Task<string?> ChangeAsync(Func<string?, string?> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        using var changer = DotNetObjectReference.Create(new Changer(change));
        try
        {
            return await (await ModuleAsync()).InvokeAsync<string?>("change", changer);
        }
        catch (JSException e)
        {
            throw new IOException("The browser couldn't keep the outbox.", e);
        }
    }

    public async Task<bool> TrySendTurnAsync(Func<Task> send)
    {
        ArgumentNullException.ThrowIfNull(send);
        var sender = new Sender(send);
        using var reference = DotNetObjectReference.Create(sender);
        try
        {
            return await (await ModuleAsync()).InvokeAsync<bool>("trySendTurn", reference);
        }
        catch (JSException e)
        {
            sender.Failure?.Throw(); // the send's own failure, as it was, not as the script passed it on
            throw new IOException("The browser couldn't hold the turn to send.", e);
        }
    }

    public async Task WatchConnectionAsync(Action back)
    {
        ArgumentNullException.ThrowIfNull(back);
        var connection = DotNetObjectReference.Create(new Connection(back)); // for as long as the tab is open
        try
        {
            await (await ModuleAsync()).InvokeVoidAsync("watchOnline", connection);
        }
        catch (JSException e)
        {
            connection.Dispose();
            throw new IOException("The browser couldn't say when it is online.", e);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_module is not null)
        {
            await _module.DisposeAsync();
        }
    }

    private async Task<IJSObjectReference> ModuleAsync()
    {
        try
        {
            return _module ??= await js.InvokeAsync<IJSObjectReference>("import", Module);
        }
        catch (JSException e)
        {
            throw new IOException("The outbox's script didn't load.", e);
        }
    }

    /// <summary>What outbox.js calls back to change the queue, while it holds the lock.</summary>
    public sealed class Changer(Func<string?, string?> change)
    {
        [JSInvokable]
        public string? Change(string? latest) => change(latest);
    }

    /// <summary>What outbox.js calls back to send, while it holds the turn.</summary>
    public sealed class Sender(Func<Task> send)
    {
        public ExceptionDispatchInfo? Failure { get; private set; }

        [JSInvokable]
        public async Task Send()
        {
            try
            {
                await send();
            }
            catch (Exception e)
            {
                Failure = ExceptionDispatchInfo.Capture(e);
                throw;
            }
        }
    }

    /// <summary>What outbox.js calls when the browser is online again.</summary>
    public sealed class Connection(Action back)
    {
        [JSInvokable]
        public void Online() => back();
    }
}
