using Microsoft.JSInterop;

namespace BudgetManager.Ui.Shell;

/// <summary>
/// When the device's connection comes back (the page's online event, in both apps: the Android app's WebView follows the
/// phone's network), so what was kept offline is sent (D6, #110). A signal for the whole app, as <see cref="AppFocus"/>
/// is: whoever needs it listens. Nothing depends on it alone: sending also follows its waits and the app's return.
/// </summary>
public sealed class AppConnection(IJSRuntime js) : IAsyncDisposable
{
    public const string Module = "./_content/BudgetManager.Ui/connection.js";

    private IJSObjectReference? _module;
    private DotNetObjectReference<AppConnection>? _self;

    /// <summary>Raised when the connection comes back (its handlers needn't be on the screens' thread).</summary>
    public event Action? Back;

    /// <summary>
    /// Starts watching. The app's shell calls it once, when the app starts (AuthGate). If the script can't run, nothing
    /// is told: what is kept still goes on its waits and when the app returns.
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
            // Not watched: nothing else changes.
        }
    }

    /// <summary>The connection came back (called by connection.js).</summary>
    [JSInvokable]
    public void OnBack() => Back?.Invoke();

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
