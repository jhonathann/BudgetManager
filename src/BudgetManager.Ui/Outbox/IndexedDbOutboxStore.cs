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

    private Task<IJSObjectReference>? _module; // imported once, by whichever call comes first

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

    public async ValueTask DisposeAsync()
    {
        if (_module is null)
        {
            return;
        }

        IJSObjectReference module;
        try
        {
            module = await _module;
        }
        catch (JSException)
        {
            return; // it never loaded: nothing to let go
        }

        await module.DisposeAsync();
    }

    private async Task<IJSObjectReference> ModuleAsync()
    {
        try
        {
            return await (_module ??= js.InvokeAsync<IJSObjectReference>("import", Module).AsTask());
        }
        catch (JSException e)
        {
            _module = null; // tried again next time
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
}
