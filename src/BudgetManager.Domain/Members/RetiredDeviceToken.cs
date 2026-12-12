namespace BudgetManager.Domain.Members;

/// <summary>
/// A device token that has been replaced by rotation (D15, token families). Kept so that if it is ever
/// presented again outside the grace period, the device is revoked: it must have been copied.
/// </summary>
public class RetiredDeviceToken
{
    /// <summary>SHA-256 of the retired token.</summary>
    public required byte[] TokenHash { get; set; }

    public Guid DeviceId { get; set; }

    public DateTimeOffset RetiredAt { get; set; }
}
