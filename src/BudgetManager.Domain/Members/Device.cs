namespace BudgetManager.Domain.Members;

/// <summary>A paired phone or browser (D15).</summary>
public class Device
{
    /// <summary>
    /// A device unused for longer than this is revoked (<see cref="RevocationReason.Idle"/>): a lost phone nobody
    /// revoked must not stay paired forever. Pairing again takes a new code from an admin.
    /// </summary>
    public static readonly TimeSpan IdleLimit = TimeSpan.FromDays(90);

    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid MemberId { get; set; }

    public Member Member { get; set; } = null!;

    public required string Name { get; set; }

    /// <summary>The pairing code this device was paired with (audit trail: who issued it, from which device).</summary>
    public Guid? PairingCodeId { get; set; }

    public DevicePlatform Platform { get; set; }

    /// <summary>SHA-256 of the current device token. The token itself is never stored.</summary>
    public required byte[] TokenHash { get; set; }

    /// <summary>
    /// SHA-256 of the token issued by the last sign-in but not used yet (D15, pending tokens). Until it is used,
    /// the current token keeps working, so a lost sign-in response never locks the device out.
    /// </summary>
    public byte[]? PendingTokenHash { get; set; }

    public required DateTimeOffset TokenRotatedAt { get; set; }

    public DateTimeOffset? LastSeenAt { get; set; }

    /// <summary>
    /// Last time the device signed in with its current token while a newer token was still unused. Normal after a
    /// lost response, but it is also what a copied token looks like (D15), so the Devices view shows it.
    /// </summary>
    public DateTimeOffset? RepeatedSignInAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? RevokedAt { get; set; }

    /// <summary>Why the device was revoked; set exactly when <see cref="RevokedAt"/> is.</summary>
    public RevocationReason? RevokedReason { get; set; }
}

public enum RevocationReason
{
    /// <summary>A replaced device token was presented again: it had been copied (D15).</summary>
    TokenReuse,

    /// <summary>An admin revoked the device.</summary>
    Admin,

    /// <summary>The device wasn't used for longer than <see cref="Device.IdleLimit"/>.</summary>
    Idle,

    /// <summary>The device signed itself out: coming back takes a new pairing code (D15).</summary>
    SignedOut,
}

public enum DevicePlatform
{
    Android,
    Web,
}
