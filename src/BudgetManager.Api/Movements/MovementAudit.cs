namespace BudgetManager.Api.Movements;

/// <summary>
/// Who added, changed or deleted a movement, from which device (#24): enough to tell, after a lost phone, what it
/// did. Never the amounts (the family's numbers stay in the database). A retry that saved nothing new isn't logged.
/// </summary>
public sealed partial class MovementAudit(ILogger<MovementAudit> logger)
{
    public void Added(Guid member, Guid device, Guid movement) => LogAdded(logger, member, device, movement);

    public void Edited(Guid member, Guid device, Guid movement) => LogEdited(logger, member, device, movement);

    public void Deleted(Guid member, Guid device, Guid movement) => LogDeleted(logger, member, device, movement);

    [LoggerMessage(Level = LogLevel.Information, Message = "Member {MemberId} (device {DeviceId}) added movement {MovementId}.")]
    private static partial void LogAdded(ILogger logger, Guid memberId, Guid deviceId, Guid movementId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Member {MemberId} (device {DeviceId}) edited movement {MovementId}.")]
    private static partial void LogEdited(ILogger logger, Guid memberId, Guid deviceId, Guid movementId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Member {MemberId} (device {DeviceId}) deleted movement {MovementId}.")]
    private static partial void LogDeleted(ILogger logger, Guid memberId, Guid deviceId, Guid movementId);
}
