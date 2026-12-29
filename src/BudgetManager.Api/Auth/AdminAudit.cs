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

    /// <summary>
    /// A member's colour, set by an admin from Familia (#91): another member's, or their own through this route. Setting
    /// one's own from Mis dispositivos is no admin action and isn't logged.
    /// </summary>
    public void MemberColorSet(Guid admin, Guid device, Guid member) => LogMemberColorSet(logger, admin, device, member);

    /// <summary>A category, concept or rubro was archived, with everything under it.</summary>
    public void Archived(Guid admin, Guid device, string kind, Guid item) => LogArchived(logger, admin, device, kind, item);

    /// <summary>A category, concept or rubro was restored, with what was archived with it.</summary>
    public void Restored(Guid admin, Guid device, string kind, Guid item) => LogRestored(logger, admin, device, kind, item);

    /// <summary>A category's opening balance changed. The amount isn't logged (the family's numbers stay in the database).</summary>
    public void OpeningBalanceSet(Guid admin, Guid device, Guid category) => LogOpeningBalanceSet(logger, admin, device, category);

    /// <summary>A month's budget shares were set (they change its targets and the carry-over). The shares aren't logged.</summary>
    public void AllocationsSet(Guid admin, Guid device, DateOnly month) => LogAllocationsSet(logger, admin, device, month);

    /// <summary>
    /// An account's settings were edited (its kind or owner changes the family's figures, #178). The settings aren't
    /// logged (the family's numbers stay in the database).
    /// </summary>
    public void AccountEdited(Guid admin, Guid device, Guid account) => LogAccountEdited(logger, admin, device, account);

    /// <summary>An account was archived (D35): it leaves «Actualizar saldos»; its history stays.</summary>
    public void AccountArchived(Guid admin, Guid device, Guid account) => LogAccountArchived(logger, admin, device, account);

    /// <summary>An archived account was restored.</summary>
    public void AccountRestored(Guid admin, Guid device, Guid account) => LogAccountRestored(logger, admin, device, account);

    [LoggerMessage(Level = LogLevel.Information, Message = "Admin {AdminId} (device {DeviceId}) edited account {AccountId}.")]
    private static partial void LogAccountEdited(ILogger logger, Guid adminId, Guid deviceId, Guid accountId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Admin {AdminId} (device {DeviceId}) archived account {AccountId}.")]
    private static partial void LogAccountArchived(ILogger logger, Guid adminId, Guid deviceId, Guid accountId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Admin {AdminId} (device {DeviceId}) restored account {AccountId}.")]
    private static partial void LogAccountRestored(ILogger logger, Guid adminId, Guid deviceId, Guid accountId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Admin {AdminId} (device {DeviceId}) set the budget shares of {Month:yyyy-MM}.")]
    private static partial void LogAllocationsSet(ILogger logger, Guid adminId, Guid deviceId, DateOnly month);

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

    [LoggerMessage(Level = LogLevel.Information, Message = "Admin {AdminId} (device {DeviceId}) set the colour of member {MemberId}.")]
    private static partial void LogMemberColorSet(ILogger logger, Guid adminId, Guid deviceId, Guid memberId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Admin {AdminId} (device {DeviceId}) archived {Kind} {ItemId} and what was under it.")]
    private static partial void LogArchived(ILogger logger, Guid adminId, Guid deviceId, string kind, Guid itemId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Admin {AdminId} (device {DeviceId}) restored {Kind} {ItemId} and what was archived with it.")]
    private static partial void LogRestored(ILogger logger, Guid adminId, Guid deviceId, string kind, Guid itemId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Admin {AdminId} (device {DeviceId}) changed the opening balance of category {CategoryId}.")]
    private static partial void LogOpeningBalanceSet(ILogger logger, Guid adminId, Guid deviceId, Guid categoryId);
}
