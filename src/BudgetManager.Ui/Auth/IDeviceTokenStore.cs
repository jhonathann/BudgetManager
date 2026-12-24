namespace BudgetManager.Ui.Auth;

/// <summary>
/// Where an app keeps its device token (D15, #108): on Android, <c>KeystoreTokenStore</c> (a file encrypted with an Android Keystore key, D32). It is the
/// device's credential: it never leaves the store but to the API's sign-in (<see cref="AppTransport"/>).
/// One for the device (every screen container's reads see the last write: a copy kept per container could send a
/// retired token, which revokes the device). <see cref="SetAsync"/> is durable when it returns (written, not queued):
/// the next sign-in may already have used the token it replaces. A store may throw; <see cref="AppTransport"/> says
/// what each failure means.
/// </summary>
public interface IDeviceTokenStore
{
    Task<string?> GetAsync();

    Task SetAsync(string deviceToken);

    Task RemoveAsync();
}
