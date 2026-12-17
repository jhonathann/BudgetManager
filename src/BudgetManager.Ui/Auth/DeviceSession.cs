using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BudgetManager.Contracts;
using BudgetManager.Contracts.Auth;
using BudgetManager.Domain.Members;
using Microsoft.JSInterop;

namespace BudgetManager.Ui.Auth;

/// <summary>
/// This device's session (D15): whether it is paired and signed in, who is signed in, and the access token the
/// screens send to the API. Pairing, signing in and signing out go through auth.js, which keeps one tab at a
/// time at it and shares the access token across tabs; this class reads what comes back. The device token
/// stays in a cookie no script can read.
/// </summary>
public sealed class DeviceSession(IJSRuntime js, HttpClient http) : IAsyncDisposable
{
    public const string Module = "./_content/BudgetManager.Ui/auth.js";

    private IJSObjectReference? _module;
    private DotNetObjectReference<DeviceSession>? _self;
    private int? _subscription;
    private int _version; // bumped on every state change, so a late answer can't undo a newer one

    public SessionState State { get; private set; } = SessionState.Starting;

    /// <summary>Who is signed in; set when <see cref="State"/> is <see cref="SessionState.SignedIn"/>.</summary>
    public MeResponse? Me { get; private set; }

    /// <summary>Whether the signed-in member is an admin (the API decides what they may do; this only shapes the screens).</summary>
    public bool IsAdmin => Me?.Role == MemberRole.Admin;

    /// <summary>Raised whenever <see cref="State"/> changes.</summary>
    public event Action? Changed;

    /// <summary>Signs in with the device's cookie, if it has one, and learns who is signed in.</summary>
    public async Task StartAsync()
    {
        var module = await ModuleAsync();
        if (_subscription is null)
        {
            _self = DotNetObjectReference.Create(this);
            _subscription = await module.InvokeAsync<int>("subscribe", _self);
        }

        await SignInAsync();
    }

    /// <summary>Tries again after the server couldn't be reached.</summary>
    public Task RetryAsync() => SignInAsync();

    /// <summary>
    /// Pairs this browser with an admin's code, then signs in. If the code worked but the sign-in after it
    /// didn't, the session becomes <see cref="SessionState.Unavailable"/>: retrying signs in with the cookie,
    /// without a code.
    /// </summary>
    public async Task<PairingOutcome> PairAsync(string code, string deviceName)
    {
        var request = JsonSerializer.Serialize(
            new RedeemPairingCodeRequest(code.Trim().ToUpperInvariant(), deviceName.Trim(), DevicePlatform.Web), ContractJson.Options);
        var result = await CallAsync<AuthResult>("pair", request);
        if (result.Paired)
        {
            if (result.Status == (int)HttpStatusCode.OK && await AcceptAsync(result.Body!, _version))
            {
                return PairingOutcome.Paired;
            }

            SetState(SessionState.Unavailable);
            return PairingOutcome.PairedNotSignedIn;
        }

        return result.Status switch
        {
            400 when ProblemTitle(result.Body) == PairingProblems.InvalidCode => PairingOutcome.InvalidCode,
            400 => PairingOutcome.Rejected,
            429 => PairingOutcome.TooManyAttempts,
            0 => PairingOutcome.Unreachable,
            _ => PairingOutcome.Failed,
        };
    }

    /// <summary>
    /// The access token to send to the API, renewed first if it is about to run out. Null if there is none: the
    /// device is no longer paired (the session becomes signed out, and the app shows pairing), or the server
    /// can't be reached right now (the session stays as it is; the screen can say its action failed).
    /// </summary>
    public async Task<string?> AccessTokenAsync()
    {
        var result = await CallAsync<AuthResult>("signIn");
        switch (result.Status)
        {
            case (int)HttpStatusCode.OK:
                var token = Token(result.Body);
                await FollowRoleChangeAsync(token);
                return token;
            case (int)HttpStatusCode.Unauthorized:
                SetSignedOut();
                return null;
            default:
                return null;
        }
    }

    /// <summary>
    /// A token issued with another role than the one shown means the member's role changed (#62): learn who is
    /// signed in again, so the menus and admin screens follow, in every tab (they all get the new token). The role
    /// is read from the token itself, so this costs no request otherwise; it only shapes the screens, the API
    /// decides. If the reload fails, the next token request tries again.
    /// </summary>
    private async Task FollowRoleChangeAsync(string token)
    {
        if (State != SessionState.SignedIn || TokenRole(token) is not { } role || role == Me!.Role)
        {
            return;
        }

        var version = _version;
        var me = await LoadMeAsync(token);
        if (me.Value is not null && version == _version)
        {
            Me = me.Value;
            SetState(SessionState.SignedIn);
        }
    }

    /// <summary>The role an access token (a JWT) was issued with, or null if it can't be read.</summary>
    private static MemberRole? TokenRole(string token)
    {
        var parts = token.Split('.');
        if (parts.Length != 3)
        {
            return null;
        }

        var payload = parts[1].Replace('-', '+').Replace('_', '/');
        try
        {
            return JsonSerializer.Deserialize<TokenClaims>(
                Convert.FromBase64String(payload.PadRight(payload.Length + ((4 - (payload.Length % 4)) % 4), '=')), ContractJson.Options)?.Role;
        }
        catch (Exception e) when (e is FormatException or JsonException)
        {
            return null;
        }
    }

    /// <summary>The one claim the screens read from an access token.</summary>
    private sealed record TokenClaims(MemberRole? Role);

    /// <summary>The server refused an access token: forget it, so the next one comes from the server.</summary>
    public async Task TokenRefusedAsync() => await (await ModuleAsync()).InvokeVoidAsync("forget");

    /// <summary>
    /// Signs this device out for good (D15): the server revokes it. True once that is certain: the server
    /// confirmed it, or the device turns out to be signed out already (revoked meanwhile, or an earlier sign-out
    /// whose answer was lost). False if it couldn't tell, and the screen says so instead of looking signed out.
    /// </summary>
    public async Task<bool> SignOutAsync()
    {
        var token = await AccessTokenAsync();
        if (token is null)
        {
            return State == SessionState.SignedOut;
        }

        var status = await SignOutWithAsync(token);
        if (status != (int)HttpStatusCode.Unauthorized)
        {
            return status == (int)HttpStatusCode.NoContent;
        }

        // Its token was refused: the device is no longer paired (then it is signed out already), or the token was
        // stale because the member's role changed (then signing in again gives a fresh one, to sign out with).
        await TokenRefusedAsync();
        var fresh = await AccessTokenAsync();
        if (fresh is null)
        {
            return State == SessionState.SignedOut;
        }

        return await SignOutWithAsync(fresh) == (int)HttpStatusCode.NoContent;
    }

    /// <summary>Asks the server to sign this device out; on success the session is signed out. Returns the status.</summary>
    private async Task<int> SignOutWithAsync(string token)
    {
        var status = await CallAsync<int>("signOut", token);
        if (status == (int)HttpStatusCode.NoContent)
        {
            SetSignedOut();
        }

        return status;
    }

    /// <summary>Another tab signed this device out.</summary>
    [JSInvokable]
    public void SignedOutElsewhere() => SetSignedOut();

    /// <summary>Another tab signed in (it may have just paired): a tab still showing pairing or a retry joins it.</summary>
    [JSInvokable]
    public Task SignedInElsewhere() => State is SessionState.SignedOut or SessionState.Unavailable ? SignInAsync() : Task.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        if (_module is not null)
        {
            if (_subscription is { } handle)
            {
                await _module.InvokeVoidAsync("unsubscribe", handle);
            }

            await _module.DisposeAsync();
        }

        _self?.Dispose();
    }

    /// <summary>Startup and retry: sign in, and say what the app should show.</summary>
    private async Task SignInAsync()
    {
        var version = _version;
        var result = await CallAsync<AuthResult>("signIn");
        if (result.Status == (int)HttpStatusCode.Unauthorized)
        {
            SetSignedOut();
        }
        else if (result.Status != (int)HttpStatusCode.OK || !await AcceptAsync(result.Body!, version))
        {
            SetState(SessionState.Unavailable); // unreachable, or the server failed: offer to retry
        }
    }

    /// <summary>
    /// Learns who is signed in with a fresh sign-in's access token. A refused token is forgotten and the server
    /// asked once more; refused again means the device is no longer paired. False if it couldn't finish. If the
    /// state changed meanwhile (another tab signed out), the newer state stands and nothing is changed.
    /// </summary>
    private async Task<bool> AcceptAsync(string signInBody, int version)
    {
        var me = await LoadMeAsync(Token(signInBody));
        if (me.Refused)
        {
            await TokenRefusedAsync();
            var token = await AccessTokenAsync();
            if (token is null)
            {
                return State == SessionState.SignedOut; // no longer paired: settled, not a failure
            }

            me = await LoadMeAsync(token);
        }

        if (version != _version)
        {
            return true;
        }

        if (me.Value is null)
        {
            return false;
        }

        Me = me.Value;
        SetState(SessionState.SignedIn);
        return true;
    }

    private async Task<(MeResponse? Value, bool Refused)> LoadMeAsync(string? accessToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "api/me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        try
        {
            using var response = await http.SendAsync(request);
            return response.IsSuccessStatusCode
                ? (await response.Content.ReadFromJsonAsync<MeResponse>(ContractJson.Options), false)
                : (null, response.StatusCode == HttpStatusCode.Unauthorized);
        }
        catch (HttpRequestException)
        {
            return (null, false);
        }
    }

    /// <summary>The access token in a successful sign-in's body (auth.js passes only a TokenResponse there).</summary>
    private static string Token(string? signInBody) =>
        JsonSerializer.Deserialize<TokenResponse>(signInBody!, ContractJson.Options)!.AccessToken;

    private static string? ProblemTitle(string? body)
    {
        try
        {
            return body is null ? null : JsonDocument.Parse(body).RootElement.GetProperty("title").GetString();
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Calls auth.js. If the script itself fails (it shouldn't), that counts as unreachable.</summary>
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

    private void SetSignedOut()
    {
        Me = null;
        SetState(SessionState.SignedOut);
    }

    private void SetState(SessionState state)
    {
        _version++;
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

    /// <summary>At startup the server couldn't be reached or failed: the app offers to retry.</summary>
    Unavailable,

    SignedIn,
}

/// <summary>How pairing went; the pairing screen says it in Spanish.</summary>
public enum PairingOutcome
{
    Paired,

    /// <summary>The code was used, but the sign-in after it failed: retrying signs in, without a code.</summary>
    PairedNotSignedIn,

    InvalidCode,

    /// <summary>The request was refused for another reason (the device name, say).</summary>
    Rejected,

    TooManyAttempts,

    Unreachable,

    Failed,
}

/// <summary>
/// What auth.js answers: the HTTP status (0 when unreachable), the response body as JSON text, and for pairing,
/// whether the code was used.
/// </summary>
public sealed record AuthResult(int Status, string? Body = null, bool Paired = false)
{
    /// <summary>Leaves the body out: it can hold an access token, which must never reach a log.</summary>
    public override string ToString() => $"AuthResult {{ Status = {Status}, Paired = {Paired} }}";
}
