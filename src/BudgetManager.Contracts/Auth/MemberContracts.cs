using BudgetManager.Domain.Members;

namespace BudgetManager.Contracts.Auth;

/// <summary>Adding a member: their name.</summary>
public sealed record AddMemberRequest(string? DisplayName);

/// <summary>Making a member an admin, or an ordinary member again.</summary>
public sealed record ChangeRoleRequest(MemberRole? Role);

/// <summary>A one-time pairing code for a member's device (the app can also show it as a QR code).</summary>
public sealed record PairingCodeResponse(Guid MemberId, string Code, DateTimeOffset ExpiresAt);

/// <summary>A device as the Devices view shows it.</summary>
public sealed record DeviceResponse(
    Guid Id,
    string Name,
    DevicePlatform Platform,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LastSeenAt,
    DateTimeOffset? RevokedAt,
    RevocationReason? RevokedReason,
    DateTimeOffset? RepeatedSignInAt,
    Guid? PairedByDeviceId);

/// <summary>A family member and their devices, for Familia; <see cref="Color"/> is theirs ("#RRGGBB", #91).</summary>
public sealed record MemberResponse(Guid Id, string DisplayName, MemberRole Role, DateTimeOffset? DeactivatedAt, IReadOnlyList<DeviceResponse> Devices, string Color);

/// <summary>
/// A family member as every screen may show them (who earned an income, who logged a movement): no role, no
/// devices. <see cref="Active"/> is false once deactivated; their past entries still name them. <see cref="Color"/>
/// is theirs on every screen ("#RRGGBB", #91).
/// </summary>
public sealed record FamilyMemberResponse(Guid Id, string DisplayName, bool Active, string Color);

/// <summary>
/// A member's new colour, one of the members' palette (#91): the signed-in member's own, or, from Familia, any active
/// member's, set by an admin.
/// </summary>
public sealed record MemberColorRequest(string? Color);
