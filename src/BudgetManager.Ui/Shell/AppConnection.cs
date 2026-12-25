using Microsoft.JSInterop;

namespace BudgetManager.Ui.Shell;

/// <summary>
/// When the device's connection comes back (the page's online event, in both apps: the Android app's WebView follows the
/// phone's network), so what was kept offline is sent (D6, #110). A signal for the whole app, as <see cref="AppFocus"/>
/// is: whoever needs it listens. Nothing depends on it alone: sending also follows its waits and the app's return.
/// </summary>
public sealed class AppConnection(IJSRuntime js, TimeProvider time) : IAsyncDisposable
{
    public const string Module = "./_content/BudgetManager.Ui/connection.js";

    /// <summary>
    /// After the connection comes back, how long its listeners wait before reaching for the server: a network is often
    /// reported a moment before it carries requests.
    /// </summary>
    public static readonly TimeSpan Settle = TimeSpan.FromSeconds(3);

    private readonly Lock _settling = new();
    private IJSObjectReference? _module;
    private DotNetObjectReference<AppConnection>? _self;
    private ITimer? _settled;

    /// <summary>Raised when the connection comes back (its handlers needn't be on the screens' thread).</summary>
    public event Action? Back;

    /// <summary>
    /// Raised <see cref="Settle"/> after the connection came back (after the last time, when it comes and goes): when
    /// to reach for the server. From the timer's thread.
    /// </summary>
    public event Action? Settled;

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
    public void OnBack()
    {
        lock (_settling)
        {
            _settled?.Dispose();
            _settled = time.CreateTimer(_ => Settled?.Invoke(), null, Settle, Timeout.InfiniteTimeSpan);
        }

        Back?.Invoke();
    }

    public async ValueTask DisposeAsync()
    {
        lock (_settling)
        {
            _settled?.Dispose();
            _settled = null;
        }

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
