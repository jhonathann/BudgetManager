namespace BudgetManager.Domain.Members;

/// <summary>A paired phone or browser (D15).</summary>
public class Device
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid MemberId { get; set; }

    public Member Member { get; set; } = null!;

    public required string Name { get; set; }

    public DevicePlatform Platform { get; set; }

    /// <summary>SHA-256 of the current device token. The token itself is never stored.</summary>
    public required byte[] TokenHash { get; set; }

    public required DateTimeOffset TokenRotatedAt { get; set; }

    public DateTimeOffset? LastSeenAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? RevokedAt { get; set; }
}

public enum DevicePlatform
{
    Android,
    Web,
}
