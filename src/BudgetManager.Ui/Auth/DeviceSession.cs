using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using BudgetManager.Contracts;
using BudgetManager.Contracts.Auth;
using BudgetManager.Domain.Members;
using Microsoft.JSInterop;

namespace BudgetManager.Ui.Auth;

/// <summary>
/// This device's session (D15): whether it is paired and signed in, who is signed in, and the access token the
/// screens send to the API. Pairing, signing in and signing out go through auth.js, which keeps one tab at a
/// time signing in; the device token itself stays in a cookie no script can read.
/// </summary>
public sealed class DeviceSession(IJSRuntime js, HttpClient http, TimeProvider time) : IAsyncDisposable
{
    public const string Module = "./_content/BudgetManager.Ui/auth.js";

    /// <summary>An access token with less than this left is renewed before use.</summary>
    private static readonly TimeSpan Fresh = TimeSpan.FromMinutes(1);

    private IJSObjectReference? _module;
    private DotNetObjectReference<DeviceSession>? _self;
    private string? _accessToken;
    private DateTimeOffset _expiresAt;

    public SessionState State { get; private set; } = SessionState.Starting;

    /// <summary>Who is signed in; set when <see cref="State"/> is <see cref="SessionState.SignedIn"/>.</summary>
    public MeResponse? Me { get; private set; }

    /// <summary>Raised whenever <see cref="State"/> changes.</summary>
    public event Action? Changed;

    /// <summary>Signs in with the device's cookie, if it has one, and learns who is signed in.</summary>
    public async Task StartAsync()
    {
        var module = await ModuleAsync();
        _self ??= DotNetObjectReference.Create(this);
        await module.InvokeVoidAsync("onSignedOutElsewhere", _self);
        await SignInAsync();
    }

    /// <summary>Tries again after the server couldn't be reached.</summary>
    public Task RetryAsync() => SignInAsync();

    /// <summary>
    /// Pairs this browser with an admin's code, then signs in. Returns why it failed, in Spanish, or null when the
    /// device is now signed in.
    /// </summary>
    public async Task<string?> PairAsync(string code, string deviceName)
    {
        var result = await (await ModuleAsync()).InvokeAsync<SignInResult>("pair", code.Trim().ToUpperInvariant(), deviceName.Trim());
        return result.Status switch
        {
            200 => await AcceptAsync(result) ? null : "Se vinculó el dispositivo, pero no se pudo iniciar sesión. Recarga la página.",
            400 when result.Title == "The pairing code is invalid or has expired." => "El código no es válido o ya venció. Pide uno nuevo.",
            400 => "Revisa el código y el nombre del dispositivo.",
            429 => "Demasiados intentos. Espera un minuto y vuelve a intentarlo.",
            0 => "No hay conexión con el servidor. Revisa tu conexión e inténtalo de nuevo.",
            _ => "No se pudo vincular el dispositivo. Inténtalo de nuevo.",
        };
    }

    /// <summary>
    /// The access token to send to the API, renewed first if it has run out. Null when the device is no longer
    /// signed in (the screens then show pairing).
    /// </summary>
    public async Task<string?> AccessTokenAsync()
    {
        if (_accessToken is not null && _expiresAt - time.GetUtcNow() > Fresh)
        {
            return _accessToken;
        }

        await SignInAsync();
        return _accessToken;
    }

    /// <summary>
    /// Signs this device out for good (D15): the server revokes it. True once the server confirmed it (or the
    /// device was already signed out); false if it couldn't, and the screen says so instead of looking signed out.
    /// </summary>
    public async Task<bool> SignOutAsync()
    {
        var token = await AccessTokenAsync();
        if (token is null)
        {
            return State == SessionState.SignedOut;
        }

        var status = await (await ModuleAsync()).InvokeAsync<int>("signOut", token);
        if (status != (int)HttpStatusCode.NoContent)
        {
            return false;
        }

        SetSignedOut();
        return true;
    }

    /// <summary>
    /// Whether signing out would leave no admin with an active device: getting back in would then take
    /// pair-device on the server (D15). Only an admin can see that, and only an admin can be the last one.
    /// </summary>
    public async Task<bool> IsLastAdminDeviceAsync()
    {
        if (Me?.Role != MemberRole.Admin)
        {
            return false;
        }

        var members = await GetAsync<List<MemberResponse>>("api/members");
        var activeAdminDevices = members?
            .Where(m => m.Role == MemberRole.Admin && m.DeactivatedAt is null)
            .Sum(m => m.Devices.Count(d => d.RevokedAt is null));
        return activeAdminDevices == 1;
    }

    /// <summary>Another tab signed this device out.</summary>
    [JSInvokable]
    public void SignedOutElsewhere() => SetSignedOut();

    public async ValueTask DisposeAsync()
    {
        _self?.Dispose();
        if (_module is not null)
        {
            await _module.DisposeAsync();
        }
    }

    private async Task SignInAsync()
    {
        var result = await (await ModuleAsync()).InvokeAsync<SignInResult>("signIn");
        switch (result.Status)
        {
            case 200:
                if (!await AcceptAsync(result))
                {
                    SetState(SessionState.Offline);
                }

                break;
            case 401:
                SetSignedOut();
                break;
            default:
                SetState(SessionState.Offline); // unreachable, or the server failed: offer to retry
                break;
        }
    }

    /// <summary>Keeps the access token and learns who is signed in. False if that failed.</summary>
    private async Task<bool> AcceptAsync(SignInResult result)
    {
        _accessToken = result.AccessToken;
        _expiresAt = result.ExpiresAt!.Value;
        Me = await GetAsync<MeResponse>("api/me");
        if (Me is null)
        {
            return false;
        }

        SetState(SessionState.SignedIn);
        return true;
    }

    private async Task<T?> GetAsync<T>(string path)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _accessToken);
        try
        {
            using var response = await http.SendAsync(request);
            return response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<T>(ContractJson.Options) : default;
        }
        catch (HttpRequestException)
        {
            return default;
        }
    }

    private void SetSignedOut()
    {
        _accessToken = null;
        Me = null;
        SetState(SessionState.SignedOut);
    }

    private void SetState(SessionState state)
    {
        State = state;
        Changed?.Invoke();
    }

    private async Task<IJSObjectReference> ModuleAsync() =>
        _module ??= await js.InvokeAsync<IJSObjectReference>("import", Module);
}

/// <summary>Where this device's session stands.</summary>
public enum SessionState
{
    /// <summary>Signing in with the device's cookie, at startup.</summary>
    Starting,

    /// <summary>Not paired, or no longer: the app shows pairing.</summary>
    SignedOut,

    /// <summary>The server couldn't be reached: the app offers to retry.</summary>
    Offline,

    SignedIn,
}

/// <summary>What auth.js answers for pairing and signing in.</summary>
public sealed record SignInResult(int Status, string? AccessToken = null, DateTimeOffset? ExpiresAt = null, string? Title = null);
