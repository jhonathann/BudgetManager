using BudgetManager.Domain.Members;
using Microsoft.JSInterop;

namespace BudgetManager.Ui.Auth;

/// <summary>
/// The web app's session transport (D15): auth.js sends the requests, because every tab shares the device's cookie.
/// It keeps one tab at a time at it and shares the access token across tabs. If the script itself fails (it
/// shouldn't), that counts as unreachable. AppTransport does the same for an app.
/// </summary>
public sealed class BrowserTransport(IJSRuntime js) : ISessionTransport, IAsyncDisposable
{
    public const string Module = "./_content/BudgetManager.Ui/auth.js";

    private IJSObjectReference? _module;

    public DevicePlatform Platform => DevicePlatform.Web;

    /// <summary>A browser's 401 is always the server's (auth.js sends the cookie it can't see): refused.</summary>
    public async Task<AuthResult> SignInAsync()
    {
        var result = await CallAsync<AuthResult>("signIn");
        return result.Status == 401 ? result with { Refused = true } : result;
    }

    public Task<AuthResult> PairAsync(string requestJson) => CallAsync<AuthResult>("pair", requestJson);

    public async Task ForgetAsync() => await (await ModuleAsync()).InvokeVoidAsync("forget");

    public Task<int> SignOutAsync(string accessToken) => CallAsync<int>("signOut", accessToken);

    public async Task<IAsyncDisposable?> SubscribeAsync(DeviceSession session)
    {
        var self = DotNetObjectReference.Create(session);
        try
        {
            var module = await ModuleAsync();
            return new Subscription(module, await module.InvokeAsync<int>("subscribe", self), self);
        }
        catch
        {
            self.Dispose();
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_module is not null)
        {
            await _module.DisposeAsync();
        }
    }

    private async Task<T> CallAsync<T>(string function, params object?[] args)
    {
        try
        {
            return await (await ModuleAsync()).InvokeAsync<T>(function, args);
        }
        catch (JSException)
        {
            return typeof(T) == typeof(int) ? (T)(object)0 : (T)(object)new AuthResult(0);
        }
    }

    private async Task<IJSObjectReference> ModuleAsync() =>
        _module ??= await js.InvokeAsync<IJSObjectReference>("import", Module);

    // Another tab's sign-in or sign-out, told to this tab's session until disposed.
    private sealed class Subscription(IJSObjectReference module, int handle, DotNetObjectReference<DeviceSession> self) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            await module.InvokeVoidAsync("unsubscribe", handle);
            self.Dispose();
        }
    }
}
