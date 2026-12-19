using Microsoft.JSInterop;

namespace BudgetManager.Ui.Shell;

/// <summary>
/// When the app comes back to the front (D29: the tab or the installed app becomes visible again), so a screen with
/// the family's shared data reloads it. There is no polling: a screen loads when it opens, again when the app
/// returns, and when its refresh button is pressed.
/// </summary>
public sealed class AppFocus(IJSRuntime js) : IAsyncDisposable
{
    public const string Module = "./_content/BudgetManager.Ui/focus.js";

    private IJSObjectReference? _module;
    private DotNetObjectReference<AppFocus>? _self;

    /// <summary>Raised when the app comes back to the front. Handlers run on the app's dispatcher themselves.</summary>
    public event Action? Returned;

    /// <summary>Starts watching, once per app; screens call it when they open.</summary>
    public async Task WatchAsync()
    {
        if (_self is not null)
        {
            return;
        }

        _self = DotNetObjectReference.Create(this);
        _module = await js.InvokeAsync<IJSObjectReference>("import", Module);
        await _module.InvokeVoidAsync("watch", _self);
    }

    /// <summary>The page became visible again (called by focus.js).</summary>
    [JSInvokable]
    public void OnReturned() => Returned?.Invoke();

    public async ValueTask DisposeAsync()
    {
        if (_module is not null)
        {
            await _module.InvokeVoidAsync("unwatch");
            await _module.DisposeAsync();
        }

        _self?.Dispose();
    }
}
