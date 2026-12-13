using BudgetManager.Domain.Members;

namespace BudgetManager.Contracts.Auth;

/// <summary>What a new device sends to pair itself (D15).</summary>
public sealed record RedeemPairingCodeRequest(string? Code, string? DeviceName, DevicePlatform? Platform);

/// <summary>
/// The device token is returned only here, once, and the device stores it securely: in this body for the Android
/// app; for a browser (platform web) in an HttpOnly cookie instead, so DeviceToken is null (D15).
/// </summary>
public sealed record RedeemPairingCodeResponse(Guid DeviceId, Guid MemberId, string? DeviceToken);
