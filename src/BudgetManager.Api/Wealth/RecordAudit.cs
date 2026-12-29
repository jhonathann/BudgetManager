namespace BudgetManager.Api.Wealth;

/// <summary>
/// Who added, changed or deleted an account's record, or saved a day's, from which device (#178, as movements, #24).
/// Never the values (the family's numbers stay in the database). A retry that saved nothing new isn't logged.
/// </summary>
public sealed partial class RecordAudit(ILogger<RecordAudit> logger)
{
    public void Added(Guid member, Guid device, Guid record) => LogAdded(logger, member, device, record);

    public void Edited(Guid member, Guid device, Guid record) => LogEdited(logger, member, device, record);

    public void Deleted(Guid member, Guid device, Guid record) => LogDeleted(logger, member, device, record);

    public void DaySaved(Guid member, Guid device, DateOnly day, int accounts) => LogDaySaved(logger, member, device, day, accounts);

    [LoggerMessage(Level = LogLevel.Information, Message = "Member {MemberId} (device {DeviceId}) added account record {RecordId}.")]
    private static partial void LogAdded(ILogger logger, Guid memberId, Guid deviceId, Guid recordId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Member {MemberId} (device {DeviceId}) edited account record {RecordId}.")]
    private static partial void LogEdited(ILogger logger, Guid memberId, Guid deviceId, Guid recordId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Member {MemberId} (device {DeviceId}) deleted account record {RecordId}.")]
    private static partial void LogDeleted(ILogger logger, Guid memberId, Guid deviceId, Guid recordId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Member {MemberId} (device {DeviceId}) saved the records of {Day:yyyy-MM-dd} for {Accounts} accounts.")]
    private static partial void LogDaySaved(ILogger logger, Guid memberId, Guid deviceId, DateOnly day, int accounts);
}
