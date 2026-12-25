using Microsoft.JSInterop;

namespace BudgetManager.Ui.Shell;

/// <summary>
/// One of the app's scripts (a JavaScript module), imported once, by whichever call needs it first; a failed import is
/// tried again by the next. Closing lets it go, and tolerates one that never loaded. Its users say what a failure means
/// to them (a store's error, nothing remembered).
/// </summary>
public sealed class ScriptModule(IJSRuntime js, string path) : IAsyncDisposable
{
    private Task<IJSObjectReference>? _module;

    /// <summary>The module, imported if it isn't yet. A failed import throws its <see cref="JSException"/>.</summary>
    public async Task<IJSObjectReference> GetAsync()
    {
        var attempt = _module ??= js.InvokeAsync<IJSObjectReference>("import", path).AsTask();
        try
        {
            return await attempt;
        }
        catch (JSException)
        {
            if (_module == attempt)
            {
                _module = null; // tried again next time (unless a caller already started that)
            }

            throw;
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
}
