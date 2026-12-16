using BudgetManager.Domain.Members;
namespace BudgetManager.Api.Auth;

/// <summary>
/// The audit log of admin actions: who (member and device), what, and on whom. Never the pairing code itself.
/// Together with pairing_codes.created_by_device_id and devices.pairing_code_id it shows where every device
/// came from.
/// </summary>
public sealed partial class AdminAudit(ILogger<AdminAudit> logger)
{
    public void MemberAdded(Guid admin, Guid device, Guid member) => LogMemberAdded(logger, admin, device, member);

    public void PairingCodeIssued(Guid admin, Guid device, Guid member) => LogPairingCodeIssued(logger, admin, device, member);

    public void DeviceRevoked(Guid admin, Guid device, Guid target) => LogDeviceRevoked(logger, admin, device, target);

    public void MemberDeactivated(Guid admin, Guid device, Guid member) => LogMemberDeactivated(logger, admin, device, member);

    public void RoleChanged(Guid admin, Guid device, Guid member, MemberRole role) => LogRoleChanged(logger, admin, device, member, role);

    [LoggerMessage(Level = LogLevel.Information, Message = "Admin {AdminId} (device {DeviceId}) added member {MemberId} and issued a pairing code.")]
    private static partial void LogMemberAdded(ILogger logger, Guid adminId, Guid deviceId, Guid memberId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Admin {AdminId} (device {DeviceId}) issued a pairing code for member {MemberId}.")]
    private static partial void LogPairingCodeIssued(ILogger logger, Guid adminId, Guid deviceId, Guid memberId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Admin {AdminId} (device {DeviceId}) revoked device {TargetDeviceId}.")]
    private static partial void LogDeviceRevoked(ILogger logger, Guid adminId, Guid deviceId, Guid targetDeviceId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Admin {AdminId} (device {DeviceId}) deactivated member {MemberId} and revoked their devices.")]
    private static partial void LogMemberDeactivated(ILogger logger, Guid adminId, Guid deviceId, Guid memberId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Admin {AdminId} (device {DeviceId}) made member {MemberId} {Role}.")]
    private static partial void LogRoleChanged(ILogger logger, Guid adminId, Guid deviceId, Guid memberId, MemberRole role);
}
