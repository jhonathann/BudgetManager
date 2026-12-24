using BudgetManager.Domain.Members;

namespace BudgetManager.Ui.Auth;

/// <summary>
/// How this device's session reaches the server (D15, #108): pairing, signing in and signing out, one at a time for
/// the device. DeviceSession decides what the answers mean; a transport only sends the requests and answers as
/// auth.js does: the status (0 when unreachable), the body as JSON text, and for pairing whether the code was used.
/// A browser uses <see cref="BrowserSession"/> (auth.js: the device token in a cookie no script can read, shared
/// across tabs); an app uses <see cref="AppSession"/> (the device token in the app's own storage). The access
/// token's body a transport returns never carries the device token.
/// </summary>
public interface ISessionTransport
{
    /// <summary>What this device is, for pairing.</summary>
    DevicePlatform Platform { get; }

    /// <summary>Signs in with the device token, or reuses an access token with more than a minute left.</summary>
    Task<AuthResult> SignInAsync();

    /// <summary>Pairs with a code (a RedeemPairingCodeRequest, as JSON), then signs in.</summary>
    Task<AuthResult> PairAsync(string requestJson);

    /// <summary>Forgets the access token: the server refused it, so the next sign-in asks the server.</summary>
    Task ForgetAsync();

    /// <summary>Signs this device out for good (the server revokes it). Returns the status: only 204 means signed out.</summary>
    Task<int> SignOutAsync(string accessToken);

    /// <summary>
    /// Tells the session when another part of this device signs in or out (a browser's other tabs); null when there
    /// is none (an app). Disposing the handle stops it.
    /// </summary>
    Task<IAsyncDisposable?> SubscribeAsync(DeviceSession session);
}
