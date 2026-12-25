using System.Diagnostics.CodeAnalysis;
using Microsoft.JSInterop;

namespace BudgetManager.Ui.Shell;

/// <summary>
/// The web app's device memory (D6, #110): memory.js, over the browser's localStorage, which every tab of the site
/// shares. A failure of the script or of the storage is nothing remembered, as <see cref="IDeviceMemory"/> promises.
/// </summary>
[SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Remembering is a shortcut: whatever the script, the storage or a page going away throws, it must not stop a sign-in or a sign-out (IDeviceMemory never throws).")]
public sealed class BrowserMemory(IJSRuntime js) : IDeviceMemory, IAsyncDisposable
{
    public const string Module = "./_content/BudgetManager.Ui/memory.js";

    private readonly ScriptModule _module = new(js, Module);

    public async Task<string?> RecallAsync(string name)
    {
        try
        {
            return await (await _module.GetAsync()).InvokeAsync<string?>("recall", name);
        }
        catch (Exception)
        {
            return null;
        }
    }

    public Task RememberAsync(string name, string? text) => QuietlyAsync("remember", name, text);

    public Task ForgetAllAsync() => QuietlyAsync("forgetAll");

    public ValueTask DisposeAsync() => _module.DisposeAsync();

    // A write that fails is lost: the next sign-in remembers it again.
    private async Task QuietlyAsync(string function, params object?[] args)
    {
        try
        {
            await (await _module.GetAsync()).InvokeVoidAsync(function, args);
        }
        catch (Exception)
        {
            // Lost.
        }
    }
}
