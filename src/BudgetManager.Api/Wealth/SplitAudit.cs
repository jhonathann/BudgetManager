namespace BudgetManager.Api.Wealth;

/// <summary>
/// Who calculated a month's savings split, from which device (#183, as the accounts' records). Never the amounts (the
/// family's numbers stay in the database). A retry that saved nothing new isn't logged.
/// </summary>
public sealed partial class SplitAudit(ILogger<SplitAudit> logger)
{
    public void Calculated(Guid member, Guid device, DateOnly month, Guid calculation) => LogCalculated(logger, member, device, month, calculation);

    [LoggerMessage(Level = LogLevel.Information, Message = "Member {MemberId} (device {DeviceId}) calculated the savings split of {Month:yyyy-MM} ({CalculationId}).")]
    private static partial void LogCalculated(ILogger logger, Guid memberId, Guid deviceId, DateOnly month, Guid calculationId);
}
