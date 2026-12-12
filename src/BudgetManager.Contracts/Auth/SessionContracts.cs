using BudgetManager.Domain.Members;

namespace BudgetManager.Contracts.Auth;

/// <summary>What a paired device sends to sign in.</summary>
public sealed record TokenRequest(string? DeviceToken);

/// <summary>
/// A short-lived access token, and the device's next device token: the one sent is no longer valid, so the
/// device must store this one before anything else.
/// </summary>
public sealed record TokenResponse(string AccessToken, DateTimeOffset ExpiresAt, string DeviceToken);

/// <summary>Who is signed in, on which device.</summary>
public sealed record MeResponse(Guid MemberId, string DisplayName, MemberRole Role, Guid DeviceId);
