using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using BudgetManager.Contracts;
using BudgetManager.Contracts.Auth;
using BudgetManager.Domain.Members;

namespace BudgetManager.Ui.Auth;

/// <summary>
/// Where an app keeps its device token (D15): on Android, SecureStorage (the Android Keystore). It is the device's
/// credential: it never leaves the store but to the API's sign-in.
/// </summary>
public interface IDeviceTokenStore
{
    Task<string?> GetAsync();

    Task SetAsync(string deviceToken);

    Task RemoveAsync();
}

/// <summary>
/// An app's session transport (#108; the Android app): what auth.js does for a browser, in C#, with the device token
/// in <see cref="IDeviceTokenStore"/> and sent in the request's body (the API's way for apps, D15). One pairing,
/// sign-in or sign-out at a time (D15: two sign-ins at once would retire a token still in use, which revokes the
/// device), the new device token stored before anything else, and the access token reused while it has more than a
/// minute left, its lifetime as the server counts it (a device clock that's off doesn't matter). A request that
/// takes longer than 15 seconds gives up (unreachable): a lost sign-in is harmless (D15).
/// </summary>
public sealed class AppSession(HttpClient http, IDeviceTokenStore store, TimeProvider time) : ISessionTransport, IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan RenewBefore = TimeSpan.FromMinutes(1);

    private readonly SemaphoreSlim _turn = new(1, 1);
    private (string Body, DateTimeOffset Deadline)? _signedIn; // the last sign-in's answer (no device token), and until when, by this device's clock

    public DevicePlatform Platform => DevicePlatform.Android;

    public async Task<AuthResult> SignInAsync()
    {
        await _turn.WaitAsync();
        try
        {
            return await SignInInTurnAsync();
        }
        finally
        {
            _turn.Release();
        }
    }

    public async Task<AuthResult> PairAsync(string requestJson)
    {
        await _turn.WaitAsync();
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
                return new AuthResult(0, Paired: false); // not the API's answer (a captive portal, say)
            }

            await store.SetAsync(deviceToken);
            _signedIn = null;
            var signedIn = await SignInInTurnAsync();
            return signedIn with { Paired = true };
        }
        finally
        {
            _turn.Release();
        }
    }

    public Task ForgetAsync()
    {
        _signedIn = null;
        return Task.CompletedTask;
    }

    public async Task<int> SignOutAsync(string accessToken)
    {
        await _turn.WaitAsync();
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "api/auth/sign-out");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            var (status, _, _) = await SendAsync(request);
            if (status == (int)HttpStatusCode.NoContent)
            {
                _signedIn = null;
                await store.RemoveAsync(); // revoked: the token is no good any more
            }

            return status;
        }
        finally
        {
            _turn.Release();
        }
    }

    /// <summary>An app has no other tabs to hear from.</summary>
    public Task<IAsyncDisposable?> SubscribeAsync(DeviceSession session) => Task.FromResult<IAsyncDisposable?>(null);

    public void Dispose() => _turn.Dispose();

    private async Task<AuthResult> SignInInTurnAsync()
    {
        if (Fresh() is { } body)
        {
            return new AuthResult(200, body);
        }

        if (await store.GetAsync() is not { } deviceToken)
        {
            return new AuthResult(401); // never paired, or signed out: the app shows pairing
        }

        var (status, answer, date) = await PostAsync("api/auth/token", JsonSerializer.Serialize(new TokenRequest(deviceToken), ContractJson.Options));
        if (status == (int)HttpStatusCode.Unauthorized)
        {
            _signedIn = null;
            await store.RemoveAsync(); // no longer paired (revoked, idle, replaced): forget it, as the API deletes a browser's cookie
            return new AuthResult(401, answer);
        }

        if (status != (int)HttpStatusCode.OK)
        {
            return new AuthResult(status, answer);
        }

        if (Read<TokenResponse>(answer!) is not { AccessToken.Length: > 0, DeviceToken: { } next } token)
        {
            return new AuthResult(0); // not the API's answer
        }

        await store.SetAsync(next); // first: the token just used is retired, and using it again revokes the device
        var issuedAt = date ?? time.GetUtcNow();
        var shown = JsonSerializer.Serialize(token with { DeviceToken = null }, ContractJson.Options);
        _signedIn = (shown, time.GetUtcNow() + (token.ExpiresAt - issuedAt));
        return new AuthResult(200, shown);
    }

    private string? Fresh() =>
        _signedIn is { } signedIn && signedIn.Deadline - time.GetUtcNow() > RenewBefore ? signedIn.Body : null;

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
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException)
        {
            return (0, null, null); // offline, timed out, or the server is unreachable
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
