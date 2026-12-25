using Microsoft.JSInterop;

namespace BudgetManager.Ui.Shell;

/// <summary>
/// When the app comes back to the front (D29: the tab or the installed app becomes visible again), so a screen with
/// the family's shared data reloads it. There is no polling: a screen loads when it opens, again when the app
/// returns, and when its refresh button is pressed (<see cref="RefreshButton"/> does both).
/// </summary>
public sealed class AppFocus(IJSRuntime js) : IAsyncDisposable
{
    public const string Module = "./_content/BudgetManager.Ui/focus.js";

    private IJSObjectReference? _module;
    private DotNetObjectReference<AppFocus>? _self;

    /// <summary>Raised when the app comes back to the front. Handlers run on the app's dispatcher themselves.</summary>
    public event Action? Returned;

    /// <summary>
    /// Starts watching. The app's shell calls it once, when the app starts (AuthGate, whatever the device's state, so
    /// a device paired later is covered too). If the script can't run, the screens still load when they open and
    /// with their refresh button.
    /// </summary>
    public async Task WatchAsync()
    {
        _self = DotNetObjectReference.Create(this);
        try
        {
            _module = await js.InvokeAsync<IJSObjectReference>("import", Module);
            await _module.InvokeVoidAsync("watch", _self);
        }
        catch (JSException)
        {
            // Refresh on return stays off; nothing else depends on it.
        }
    }

    /// <summary>The page became visible again (called by focus.js).</summary>
    [JSInvokable]
    public void OnReturned() => Returned?.Invoke();

    public async ValueTask DisposeAsync()
    {
        if (_module is not null)
        {
            try
            {
                await CloseAsync(_module);
            }
            catch (JSDisconnectedException)
            {
                // The page is already gone (the Android app's WebView torn down): so is its listener.
            }
        }

        _self?.Dispose();
    }

    private static async Task CloseAsync(IJSObjectReference module)
    {
        await module.InvokeVoidAsync("unwatch");
        await module.DisposeAsync();
    }
}
