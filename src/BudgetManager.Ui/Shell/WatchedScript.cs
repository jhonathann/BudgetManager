using Microsoft.JSInterop;

namespace BudgetManager.Ui.Shell;

/// <summary>
/// One of the app's scripts that watches the page for a listener of the app's, and calls it back (focus.js for
/// <see cref="AppFocus"/>, connection.js for <see cref="AppConnection"/>, new-movement-key.js for the Ctrl+Enter key):
/// loaded, told to watch, and on closing told to stop. Each script keeps one watcher for the whole page, so a script
/// closed while it loads never watches: its stopping could end a newer watcher's. If it can't load or watch, nothing is
/// watched (its users say what that costs), and a page already gone (the Android app's WebView torn down) has nothing
/// left to stop.
/// </summary>
public sealed class WatchedScript<T>(IJSRuntime js, string path, T listener) : IAsyncDisposable
    where T : class
{
    private IJSObjectReference? _module;
    private DotNetObjectReference<T>? _self;
    private bool _closed;

    /// <summary>Loads the script and has it watch, calling the listener back.</summary>
    public async Task WatchAsync()
    {
        try
        {
            var module = await js.InvokeAsync<IJSObjectReference>("import", path);
            if (_closed)
            {
                await LetGoAsync(module, watching: false);
                return;
            }

            _module = module; // set first: closing now stops it, after its watching (the calls keep their order)
            await module.InvokeVoidAsync("watch", _self = DotNetObjectReference.Create(listener));
        }
        catch (JSException)
        {
            // Not watched.
        }
    }

    public async ValueTask DisposeAsync()
    {
        _closed = true;
        if (_module is { } module)
        {
            _module = null;
            await LetGoAsync(module, watching: true);
        }

        _self?.Dispose();
    }

    private static async Task LetGoAsync(IJSObjectReference module, bool watching)
    {
        try
        {
            if (watching)
            {
                await module.InvokeVoidAsync("unwatch");
            }

            await module.DisposeAsync();
        }
        catch (JSDisconnectedException)
        {
            // The page is already gone: so is its watcher.
        }
    }
}
