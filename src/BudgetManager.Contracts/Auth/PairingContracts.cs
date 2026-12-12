using BudgetManager.Domain.Members;

namespace BudgetManager.Contracts.Auth;

/// <summary>What a new device sends to pair itself (D15).</summary>
public sealed record RedeemPairingCodeRequest(string? Code, string? DeviceName, DevicePlatform? Platform);

/// <summary>The device token is returned only in this response, once. The device stores it securely.</summary>
public sealed record RedeemPairingCodeResponse(Guid DeviceId, Guid MemberId, string DeviceToken);
