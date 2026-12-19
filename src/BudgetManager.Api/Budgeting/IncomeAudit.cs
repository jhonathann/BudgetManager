namespace BudgetManager.Api.Budgeting;

/// <summary>
/// Who added, changed or deleted an income entry, from which device (#22): enough to tell, after a lost phone, what
/// it did. Never the amounts (the family's numbers stay in the database). A retry that saved nothing new isn't logged.
/// </summary>
public sealed partial class IncomeAudit(ILogger<IncomeAudit> logger)
{
    public void Added(Guid member, Guid device, Guid entry) => LogAdded(logger, member, device, entry);

    public void Edited(Guid member, Guid device, Guid entry) => LogEdited(logger, member, device, entry);

    public void Deleted(Guid member, Guid device, Guid entry) => LogDeleted(logger, member, device, entry);

    [LoggerMessage(Level = LogLevel.Information, Message = "Member {MemberId} (device {DeviceId}) added income entry {EntryId}.")]
    private static partial void LogAdded(ILogger logger, Guid memberId, Guid deviceId, Guid entryId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Member {MemberId} (device {DeviceId}) edited income entry {EntryId}.")]
    private static partial void LogEdited(ILogger logger, Guid memberId, Guid deviceId, Guid entryId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Member {MemberId} (device {DeviceId}) deleted income entry {EntryId}.")]
    private static partial void LogDeleted(ILogger logger, Guid memberId, Guid deviceId, Guid entryId);
}
