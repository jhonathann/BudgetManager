using Microsoft.JSInterop;

namespace BudgetManager.Ui.Shell;

/// <summary>
/// The web app's device memory (D6, #110): memory.js, over the browser's localStorage, which every tab of the site
/// shares. A failure of the script or of the storage is nothing remembered, as <see cref="IDeviceMemory"/> promises.
/// </summary>
public sealed class BrowserMemory(IJSRuntime js) : IDeviceMemory, IAsyncDisposable
{
    public const string Module = "./_content/BudgetManager.Ui/memory.js";

    private Task<IJSObjectReference>? _module; // imported once, by whichever call comes first

    public async Task<string?> RecallAsync(string name)
    {
        try
        {
            return await (await ModuleAsync()).InvokeAsync<string?>("recall", name);
        }
        catch (JSException)
        {
            return null;
        }
    }

    public async Task RememberAsync(string name, string? text)
    {
        try
        {
            await (await ModuleAsync()).InvokeVoidAsync("remember", name, text);
        }
        catch (JSException)
        {
            // Lost: the next sign-in remembers it again.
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
        catch (JSException)
        {
            _module = null; // tried again next time
            throw;
        }
    }
}
