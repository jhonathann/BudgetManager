using Microsoft.JSInterop;

namespace BudgetManager.Ui.Shell;

/// <summary>
/// When the app comes back to the front (D29: the tab or the installed app becomes visible again), so a screen with
/// the family's shared data reloads it. There is no polling: a screen loads when it opens, again when the app
/// returns, and when its refresh button is pressed (<see cref="RefreshButton"/> does both).
/// </summary>
public sealed class AppFocus : IAsyncDisposable
{
    public const string Module = "./_content/BudgetManager.Ui/focus.js";

    private readonly WatchedScript<AppFocus> _script;

    public AppFocus(IJSRuntime js) => _script = new(js, Module, this);

    /// <summary>Raised when the app comes back to the front. Handlers run on the app's dispatcher themselves.</summary>
    public event Action? Returned;

    /// <summary>
    /// Starts watching. The app's shell calls it once, when the app starts (AuthGate, whatever the device's state, so
    /// a device paired later is covered too). If the script can't run, the screens still load when they open and
    /// with their refresh button.
    /// </summary>
    public Task WatchAsync() => _script.WatchAsync();

    /// <summary>The page became visible again (called by focus.js).</summary>
    [JSInvokable]
    public void OnReturned() => Returned?.Invoke();

    public ValueTask DisposeAsync() => _script.DisposeAsync();
}
