using BudgetManager.Domain.Members;

namespace BudgetManager.Contracts.Auth;

/// <summary>The titles of pairing's problem responses, which the apps tell apart (a title is part of the contract).</summary>
public static class PairingProblems
{
    /// <summary>The same answer for an unknown, used, expired or deactivated member's code: nothing to learn by guessing.</summary>
    public const string InvalidCode = "The pairing code is invalid or has expired.";
}

/// <summary>What a new device sends to pair itself (D15).</summary>
public sealed record RedeemPairingCodeRequest(string? Code, string? DeviceName, DevicePlatform? Platform);

/// <summary>
/// The device token is returned only here, once, and the device stores it securely: in this body for the Android
/// app; for a browser (platform web) in an HttpOnly cookie instead, so DeviceToken is null (D15).
/// </summary>
public sealed record RedeemPairingCodeResponse(Guid DeviceId, Guid MemberId, string? DeviceToken);
