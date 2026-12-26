using Microsoft.JSInterop;

namespace BudgetManager.Ui.Shell;

/// <summary>
/// When the device's connection comes back (the page's online event, in both apps: the Android app's WebView follows the
/// phone's network), so what was kept offline is sent (D6, #110). A signal for the whole app, as <see cref="AppFocus"/>
/// is: whoever needs it listens. Nothing depends on it alone: sending also follows its waits and the app's return.
/// </summary>
public sealed class AppConnection : IAsyncDisposable
{
    public const string Module = "./_content/BudgetManager.Ui/connection.js";

    /// <summary>
    /// After the connection comes back, how long its listeners wait before reaching for the server: a network is often
    /// reported a moment before it carries requests.
    /// </summary>
    public static readonly TimeSpan Settle = TimeSpan.FromSeconds(3);

    private readonly Lock _settling = new();
    private readonly WatchedScript<AppConnection> _script;
    private readonly TimeProvider _time;
    private ITimer? _settled;

    public AppConnection(IJSRuntime js, TimeProvider time)
    {
        _script = new(js, Module, this);
        _time = time;
    }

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
    public Task WatchAsync() => _script.WatchAsync();

    /// <summary>The connection came back (called by connection.js).</summary>
    [JSInvokable]
    public void OnBack()
    {
        lock (_settling)
        {
            _settled?.Dispose();
            _settled = _time.CreateTimer(_ => Settled?.Invoke(), null, Settle, Timeout.InfiniteTimeSpan);
        }

        Back?.Invoke();
    }

    // The script stops first: a return it reports meanwhile starts no wait that outlives the app.
    public async ValueTask DisposeAsync()
    {
        await _script.DisposeAsync();
        lock (_settling)
        {
            _settled?.Dispose();
            _settled = null;
        }
    }
}
