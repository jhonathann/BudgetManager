namespace BudgetManager.Api.Budgeting;

/// <summary>
/// Who changed or deleted an income entry, from which device (#22): enough to tell, after a lost phone, what it did.
/// Never the amounts (the family's numbers stay in the database). Who recorded an entry is its <c>created_by</c>.
/// </summary>
public sealed partial class IncomeAudit(ILogger<IncomeAudit> logger)
{
    public void Edited(Guid member, Guid device, Guid entry) => LogEdited(logger, member, device, entry);

    public void Deleted(Guid member, Guid device, Guid entry) => LogDeleted(logger, member, device, entry);

    [LoggerMessage(Level = LogLevel.Information, Message = "Member {MemberId} (device {DeviceId}) edited income entry {EntryId}.")]
    private static partial void LogEdited(ILogger logger, Guid memberId, Guid deviceId, Guid entryId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Member {MemberId} (device {DeviceId}) deleted income entry {EntryId}.")]
    private static partial void LogDeleted(ILogger logger, Guid memberId, Guid deviceId, Guid entryId);
}
