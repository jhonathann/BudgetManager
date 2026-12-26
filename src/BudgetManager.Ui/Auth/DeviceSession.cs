using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BudgetManager.Contracts;
using BudgetManager.Contracts.Auth;
using BudgetManager.Domain.Members;
using BudgetManager.Ui.Shell;
using Microsoft.JSInterop;

namespace BudgetManager.Ui.Auth;

/// <summary>
/// This device's session (D15): whether it is paired and signed in, who is signed in, and the access token the
/// screens send to the API. Pairing, signing in and signing out go through the device's transport (#108: auth.js in
/// a browser, which keeps one tab at a time at it and shares the access token across tabs; AppTransport in an app);
/// this class reads what comes back. The device token stays where the transport keeps it (a browser's cookie no
/// script can read; an app's secure storage). Who signed in last is remembered on the device (<see cref="IDeviceMemory"/>),
/// so a device that can't reach the server opens as that member (<see cref="Unconfirmed"/>, D6); and everything the device
/// remembers goes through it, never while signing out or signed out (<see cref="RememberAsync"/>).
/// </summary>
public sealed class DeviceSession(ISessionTransport transport, HttpClient http, IDeviceMemory memory) : IAsyncDisposable
{
    /// <summary>The name the signed-in member is remembered under.</summary>
    public const string MemberMemory = "member";


    private bool _subscribed;
    private IAsyncDisposable? _subscription; // the other tabs', in a browser
    private int _version; // bumped on every state change, so a late answer can't undo a newer one
    private bool _unpaired; // the last sign-out was the device no longer paired (not merely a token it couldn't read)
    private bool _signingOut; // a sign-out under way: nothing is remembered meanwhile (it forgot first)

    public SessionState State { get; private set; } = SessionState.Starting;

    /// <summary>Who is signed in; set when <see cref="State"/> is <see cref="SessionState.SignedIn"/>.</summary>
    public MeResponse? Me { get; private set; }

    /// <summary>What this device is (a browser, the Android app): what it pairs as.</summary>
    public DevicePlatform Platform => transport.Platform;

    /// <summary>
    /// Signed in as the member this device remembers, not yet confirmed by the server (it couldn't be reached at
    /// startup, D6): the screens work with what the device keeps, and the next sign-in or access token that reaches the
    /// server confirms it, or signs the device out. How long a device stays so isn't limited (the user's choice).
    /// </summary>
    public bool Unconfirmed { get; private set; }

    /// <summary>Whether the signed-in member is an admin (the API decides what they may do; this only shapes the screens).</summary>
    public bool IsAdmin => Me?.Role == MemberRole.Admin;

    /// <summary>Raised whenever <see cref="State"/> changes.</summary>
    public event Action? Changed;

    /// <summary>
    /// This device is no longer paired: it signed out here, or the server refused its token (revoked, idle, replaced;
    /// D15). What it kept for its member goes (the outbox, D6). Not raised when it simply has no token it can read, nor
    /// for another tab's sign-out (that tab's own raised it).
    /// </summary>
    public event Action? Unpaired;

    /// <summary>Signs in with the device's token, if it has one, and learns who is signed in.</summary>
    public async Task StartAsync()
    {
        if (!_subscribed)
        {
            _subscribed = true;
            _subscription = await transport.SubscribeAsync(this);
        }

        await SignInAsync();
    }

    /// <summary>Tries again after the server couldn't be reached (signed in as the member remembered, or not at all).</summary>
    public Task RetryAsync() => SignInAsync();

    /// <summary>
    /// The server may be reachable again (the connection came back, the app returned to the front): a device not
    /// signed in for real (<see cref="SessionState.Unavailable"/>, or <see cref="Unconfirmed"/>) tries.
    /// </summary>
    public Task ReachableAsync() => AwaitingServer ? SignInAsync() : Task.CompletedTask;

    // Not signed in for real: offering to retry, or signed in as the member remembered (only ever while signed in).
    private bool AwaitingServer => State == SessionState.Unavailable || Unconfirmed;

    /// <summary>
    /// Pairs this device with an admin's code, then signs in. If the code worked but the sign-in after it
    /// didn't, the session becomes <see cref="SessionState.Unavailable"/>: retrying signs in with the device's
    /// token, without a code (an app that couldn't keep the token shows pairing again, as the code is used, or signs in with a token it had before).
    /// </summary>
    public async Task<PairingOutcome> PairAsync(string code, string deviceName)
    {
        var request = JsonSerializer.Serialize(
            new RedeemPairingCodeRequest(code.Trim().ToUpperInvariant(), deviceName.Trim(), transport.Platform), ContractJson.Options);
        var result = await transport.PairAsync(request);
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
        var result = await transport.SignInAsync();
        switch (result.Status)
        {
            case (int)HttpStatusCode.OK:
                var token = Token(result.Body);
                await ReloadMemberIfNeededAsync(token);
                return token;
            case (int)HttpStatusCode.Unauthorized:
                SetSignedOut(unpaired: result.Refused);
                return null;
            default:
                return null;
        }
    }

    /// <summary>
    /// A token issued with another role than the one shown means the member's role changed (#62): learn who is
    /// signed in again, so the menus and admin screens follow, in every tab (they all get the new token). The role
    /// is read from the token itself, so this costs no request otherwise; it only shapes the screens, the API
    /// decides. A device signed in as the member it remembers (<see cref="Unconfirmed"/>) learns who it is with its
    /// first token too. If the reload fails, the next token request tries again.
    /// </summary>
    private async Task ReloadMemberIfNeededAsync(string token)
    {
        var needed = State == SessionState.SignedIn && (Unconfirmed || (TokenRole(token) is { } role && role != Me!.Role));
        if (!needed)
        {
            return;
        }

        var version = _version;
        var me = await LoadMeAsync(token);
        if (me.Value is not null && version == _version)
        {
            await SignedInAsAsync(me.Value);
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
    public Task TokenRefusedAsync() => transport.ForgetAsync();

    /// <summary>
    /// Signs this device out for good (D15): the server revokes it. True once that is certain: the server
    /// confirmed it, or the device turns out to be signed out already (revoked meanwhile, or an earlier sign-out
    /// whose answer was lost). False if it couldn't tell, and the screen says so instead of looking signed out.
    /// </summary>
    public async Task<bool> SignOutAsync()
    {
        _signingOut = true; // a sign-in landing meanwhile (its own token, the outbox's) remembers nothing
        var done = false;
        try
        {
            await memory.ForgetAllAsync(); // first: an answer lost on the way must not leave this member to open as
            done = await SignOutForgottenAsync();
        }
        finally
        {
            _signingOut = false;
        }

        if (!done)
        {
            await memory.ForgetAllAsync(); // and again: another tab (sharing the memory) may have remembered meanwhile
        }

        return done;
    }

    private async Task<bool> SignOutForgottenAsync()
    {
        var token = await AccessTokenAsync();
        if (token is null)
        {
            return State == SessionState.SignedOut && _unpaired; // refused: done; only no token it can read: not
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
            return State == SessionState.SignedOut && _unpaired;
        }

        return await SignOutWithAsync(fresh) == (int)HttpStatusCode.NoContent;
    }

    /// <summary>Asks the server to sign this device out; on success the session is signed out. Returns the status.</summary>
    private async Task<int> SignOutWithAsync(string token)
    {
        var status = await transport.SignOutAsync(token);
        if (status == (int)HttpStatusCode.NoContent)
        {
            SetSignedOut(unpaired: true);
        }

        return status;
    }

    /// <summary>Another tab signed this device out.</summary>
    [JSInvokable]
    public void SignedOutElsewhere() => SetSignedOut(unpaired: false);

    /// <summary>
    /// Another tab signed in (it may have just paired): a tab still showing pairing or a retry, or signed in as the
    /// member it remembers, joins it.
    /// </summary>
    [JSInvokable]
    public Task SignedInElsewhere() => State == SessionState.SignedOut ? SignInAsync() : ReachableAsync();

    public async ValueTask DisposeAsync()
    {
        if (_subscription is not null)
        {
            await _subscription.DisposeAsync();
            _subscription = null;
        }
    }

    /// <summary>Startup and retry: sign in, and say what the app should show.</summary>
    private async Task SignInAsync()
    {
        var version = _version;
        var result = await transport.SignInAsync();
        if (result.Status == (int)HttpStatusCode.Unauthorized)
        {
            SetSignedOut(unpaired: result.Refused);
        }
        else if (result.Status != (int)HttpStatusCode.OK || !await AcceptAsync(result.Body!, version))
        {
            await UnreachedAsync(version);
        }
    }

    /// <summary>
    /// The server couldn't be reached, or failed: signed in as the member this device remembers (D6), or, with none,
    /// the app offers to retry. A device already signed in that way, or already offering to retry, stays as it is (so
    /// a retry that fails can't undo one that succeeded meanwhile).
    /// </summary>
    private async Task UnreachedAsync(int version)
    {
        if (AwaitingServer)
        {
            return;
        }

        var remembered = await RecallMemberAsync();
        if (version != _version)
        {
            return; // a newer state stands (another tab signed out, say)
        }

        if (remembered is null)
        {
            SetState(SessionState.Unavailable);
            return;
        }

        (Me, Unconfirmed) = (remembered, true);
        SetState(SessionState.SignedIn);
    }

    /// <summary>
    /// The member this device remembers, or null: none, or what it holds isn't a whole member this app wrote (a role
    /// left out would read as the first, admin: <see cref="KeptText"/> wants every field).
    /// </summary>
    private async Task<MeResponse?> RecallMemberAsync() =>
        KeptText.Read<MeResponse>(
            await memory.RecallAsync(MemberMemory),
            member => member.MemberId != Guid.Empty && member.DeviceId != Guid.Empty && !string.IsNullOrWhiteSpace(member.DisplayName));

    /// <summary>
    /// Keeps <paramref name="text"/> on the device for what the screens need offline (D6: the category tree), only while
    /// signed in and not signing out (what a load answers after a sign-out began must not outlive it); otherwise
    /// nothing. All of it is forgotten when the device signs out. Screens keep and read what the device remembers only
    /// through the session; who signed in is the session's own (<see cref="MemberMemory"/> is refused).
    /// </summary>
    public Task RememberAsync(string name, string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return name == MemberMemory ? throw new ArgumentException("Who signed in is the session's own to remember.", nameof(name)) : KeepAsync(name, text);
    }

    /// <summary>What the device remembers under <paramref name="name"/>, or null (a screen's, kept with <see cref="RememberAsync"/>).</summary>
    public Task<string?> RecallAsync(string name) => memory.RecallAsync(name);

    // The one guarded write: only while signed in and not signing out.
    private Task KeepAsync(string name, string text) =>
        State == SessionState.SignedIn && !_signingOut ? memory.RememberAsync(name, text) : Task.CompletedTask;

    /// <summary>
    /// Signed in, as the server says (confirmed): shown, and remembered for a start with no connection, unless a
    /// sign-out is under way (it forgot first, D6).
    /// </summary>
    private async Task SignedInAsAsync(MeResponse me)
    {
        (Me, Unconfirmed) = (me, false);
        SetState(SessionState.SignedIn);
        await KeepAsync(MemberMemory, KeptText.Write(me));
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

        await SignedInAsAsync(me.Value);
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
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or ObjectDisposedException)
        {
            return (null, false); // unreachable, it took too long (HttpClient's own timeout), or its window closed (#142)
        }
    }

    /// <summary>The access token in a successful sign-in's body (a transport passes only a TokenResponse there).</summary>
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

    private void SetSignedOut(bool unpaired)
    {
        (Me, _unpaired, Unconfirmed) = (null, unpaired, false);
        SetState(SessionState.SignedOut);
        _ = memory.ForgetAllAsync(); // signed out: nothing to open with (it never throws)
        if (unpaired)
        {
            Unpaired?.Invoke();
        }
    }

    private void SetState(SessionState state)
    {
        _version++;
        State = state;
        Changed?.Invoke();
    }
}

/// <summary>Where this device's session stands.</summary>
public enum SessionState
{
    /// <summary>Signing in with the device's token, at startup.</summary>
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

    /// <summary>
    /// The code was used, but the sign-in after it failed: retrying signs in, without a code (unless an app couldn't
    /// keep the token: then retrying shows pairing again and a new code is needed, or signs in with a token it had before).
    /// </summary>
    PairedNotSignedIn,

    InvalidCode,

    /// <summary>The request was refused for another reason (the device name, say).</summary>
    Rejected,

    TooManyAttempts,

    Unreachable,

    Failed,
}
