using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using BudgetManager.Contracts;
using BudgetManager.Contracts.Auth;
using BudgetManager.Domain.Members;

namespace BudgetManager.Ui.Auth;

/// <summary>
/// An app's session transport (#108; the Android app): what auth.js does for a browser, in C#, with the device token
/// in <see cref="IDeviceTokenStore"/> and sent in the request's body (the API's way for apps, D15). Change the two
/// together, and both their tests.
/// <list type="bullet">
/// <item>One pairing, sign-in or sign-out at a time for the whole device (<see cref="DeviceTurn"/>, one for the app,
/// however many screens it hosts: D15, two sign-ins at once would retire a token still in use, which revokes the
/// device).</item>
/// <item>The new device token stored before anything else.</item>
/// <item>The access token reused while it has more than a minute left, by its lifetime as the server counts it (a
/// device clock that's off doesn't matter).</item>
/// <item>A request that takes longer than 15 seconds gives up (unreachable): a lost sign-in is harmless (D15).</item>
/// <item>A store that fails is not the end of the app (the user's choice): a token it can't read counts as none for now
/// (the app shows pairing; the token is kept, so a passing error clears itself at the next start, and pairing writes
/// over it otherwise), one it can't save as unreachable (the token it has is still current: the next sign-in is a
/// harmless retry), one it can't save after pairing as paired but not signed in (retrying shows pairing again, as the
/// code is used, or signs in with a token the device had before), and one it can't remove as removed (the server no longer accepts it).</item>
/// </list>
/// </summary>
public sealed class AppTransport(HttpClient http, IDeviceTokenStore store, TimeProvider time, DeviceTurn turn) : ISessionTransport
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan RenewBefore = TimeSpan.FromMinutes(1);

    public DevicePlatform Platform => DevicePlatform.Android;

    public async Task<AuthResult> SignInAsync()
    {
        await turn.Lock.WaitAsync();
        try
        {
            return await SignInLockedAsync();
        }
        finally
        {
            turn.Lock.Release();
        }
    }

    public async Task<AuthResult> PairAsync(string requestJson)
    {
        await turn.Lock.WaitAsync();
        try
        {
            if (Fresh() is { } body)
            {
                return new AuthResult(200, body, Paired: true); // already signed in: doesn't pair again
            }

            var (status, redeemed, _) = await PostAsync("api/pairing/redeem", requestJson);
            if (status != (int)HttpStatusCode.OK)
            {
                return new AuthResult(status, redeemed);
            }

            if (Read<RedeemPairingCodeResponse>(redeemed!)?.DeviceToken is not { } deviceToken)
            {
                return new AuthResult(0); // not the API's answer (a captive portal, say)
            }

            turn.SignedIn = null;
            if (!await StoreAsync(deviceToken))
            {
                return new AuthResult(0, Paired: true); // the code is used: paired, not signed in (a retry shows pairing again, or signs in with an older token)
            }

            return await SignInLockedAsync() with { Paired = true };
        }
        finally
        {
            turn.Lock.Release();
        }
    }

    public Task ForgetAsync()
    {
        turn.SignedIn = null;
        return Task.CompletedTask;
    }

    public async Task<int> SignOutAsync(string accessToken)
    {
        await turn.Lock.WaitAsync();
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "api/auth/sign-out");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            var (status, _, _) = await SendAsync(request);
            if (status == (int)HttpStatusCode.NoContent)
            {
                turn.SignedIn = null;
                await RemoveAsync(); // revoked: the token is no good any more
            }

            return status;
        }
        finally
        {
            turn.Lock.Release();
        }
    }

    /// <summary>An app has no other tabs to hear from.</summary>
    public Task<IAsyncDisposable?> SubscribeAsync(DeviceSession session) => Task.FromResult<IAsyncDisposable?>(null);

    // auth.js's signInLocked: the device's turn is held.
    private async Task<AuthResult> SignInLockedAsync()
    {
        if (Fresh() is { } body)
        {
            return new AuthResult(200, body);
        }

        if (await ReadStoredAsync() is not { } deviceToken)
        {
            return new AuthResult(401); // never paired, signed out, or unreadable: the app shows pairing
        }

        var (status, answer, date) = await PostAsync("api/auth/token", JsonSerializer.Serialize(new TokenRequest(deviceToken), ContractJson.Options));
        if (status == (int)HttpStatusCode.Unauthorized)
        {
            turn.SignedIn = null;
            await RemoveAsync(); // no longer paired (revoked, idle, replaced): forget it, as the API deletes a browser's cookie
            return new AuthResult(401, answer, Refused: true);
        }

        if (status != (int)HttpStatusCode.OK)
        {
            return new AuthResult(status, answer);
        }

        if (Read<TokenResponse>(answer!) is not { AccessToken.Length: > 0, DeviceToken: { } next } token || token.ExpiresAt == default)
        {
            return new AuthResult(0); // not the API's answer
        }

        if (!await StoreAsync(next)) // first, and durably: the next sign-in uses it, which retires the one just sent
        {
            return new AuthResult(0); // the token it has is still current (D15), so the next sign-in is a harmless retry
        }

        var issuedAt = date ?? time.GetUtcNow();
        var shown = JsonSerializer.Serialize(token with { DeviceToken = null }, ContractJson.Options);
        turn.SignedIn = (shown, time.GetUtcNow() + (token.ExpiresAt - issuedAt));
        return new AuthResult(200, shown);
    }

    private string? Fresh() =>
        turn.SignedIn is { } signedIn && signedIn.Deadline - time.GetUtcNow() > RenewBefore ? signedIn.Body : null;

    // The store's own failures, as the class summary says. Any exception: what an app's storage throws isn't ours to
    // list (Android's Keystore has several), and none of them may take the app down.
#pragma warning disable CA1031 // Do not catch general exception types: see above
    private async Task<string?> ReadStoredAsync()
    {
        try
        {
            return await store.GetAsync();
        }
        catch (Exception)
        {
            return null; // unreadable for now: pairing, the token kept (a passing error clears itself)
        }
    }

    private async Task<bool> StoreAsync(string deviceToken)
    {
        try
        {
            await store.SetAsync(deviceToken);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private async Task RemoveAsync()
    {
        try
        {
            await store.RemoveAsync();
        }
        catch (Exception)
        {
            // The server no longer accepts it; a token left behind is refused at the next sign-in.
        }
    }
#pragma warning restore CA1031

    private async Task<(int Status, string? Body, DateTimeOffset? Date)> PostAsync(string path, string json)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        return await SendAsync(request);
    }

    private async Task<(int Status, string? Body, DateTimeOffset? Date)> SendAsync(HttpRequestMessage request)
    {
        using var timeout = new CancellationTokenSource(Timeout, time);
        try
        {
            using var response = await http.SendAsync(request, timeout.Token);
            return ((int)response.StatusCode, await response.Content.ReadAsStringAsync(timeout.Token), response.Headers.Date);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or ObjectDisposedException)
        {
            return (0, null, null); // offline, timed out, the server unreachable, or its window closed meanwhile (#142)
        }
    }

    // An answer's body: there is one whenever the server answered (empty at worst).
    private static T? Read<T>(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(json, ContractJson.Options);
        }
        catch (JsonException)
        {
            return default;
        }
    }
}

/// <summary>
/// The device's one turn at the server and its last sign-in, shared by every <see cref="AppTransport"/> of the app (one
/// per screen container: D15's "one sign-in at a time" is per device, and Android may build a new container while the
/// old one is still signing in). Registered once for the app.
/// </summary>
public sealed class DeviceTurn : IDisposable
{
    internal SemaphoreSlim Lock { get; } = new(1, 1);

    /// <summary>The last sign-in's answer (no device token), and until when, by this device's clock.</summary>
    internal (string Body, DateTimeOffset Deadline)? SignedIn { get; set; }

    public void Dispose() => Lock.Dispose();
}
