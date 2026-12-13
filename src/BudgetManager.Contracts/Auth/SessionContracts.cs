using BudgetManager.Domain.Members;

namespace BudgetManager.Contracts.Auth;

/// <summary>
/// What a paired device sends to sign in: its device token, or nothing (<c>{}</c>) from a browser, whose token
/// is in its cookie (D15).
/// </summary>
public sealed record TokenRequest(string? DeviceToken);

/// <summary>
/// A short-lived access token, and the device's next device token, which it must store before anything else.
/// A token sent in the body gets the next one in the body; a token from the cookie gets it in the cookie, and
/// DeviceToken is null.
/// </summary>
public sealed record TokenResponse(string AccessToken, DateTimeOffset ExpiresAt, string? DeviceToken);

/// <summary>Who is signed in, on which device.</summary>
public sealed record MeResponse(Guid MemberId, string DisplayName, MemberRole Role, Guid DeviceId);
