namespace BudgetManager.Domain.Members;

/// <summary>A one-time code that pairs a new device to a member (D15).</summary>
public class PairingCode
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    /// <summary>The member whose device this code pairs.</summary>
    public Guid MemberId { get; set; }

    /// <summary>Hash of the code. The code itself is shown once and never stored.</summary>
    public required byte[] CodeHash { get; set; }

    /// <summary>The admin who issued it; null for the bootstrap code created on the server.</summary>
    public Guid? CreatedBy { get; set; }

    /// <summary>The admin's device that issued it (audit trail); null when issued by the server tool.</summary>
    public Guid? CreatedByDeviceId { get; set; }

    public required DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset? UsedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
