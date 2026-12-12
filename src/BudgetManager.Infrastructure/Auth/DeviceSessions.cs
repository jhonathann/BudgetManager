using BudgetManager.Domain.Members;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BudgetManager.Infrastructure.Auth;

/// <summary>A signed-in device: who it belongs to, and its new device token (returned only here, once).</summary>
public sealed record DeviceSession(Guid DeviceId, Guid MemberId, MemberRole Role, string DeviceToken);

/// <summary>
/// Device token rotation with reuse detection (D15). Every time a device signs in, its token is replaced
/// and the old one is remembered. If an old token comes back later, it was copied: the device is revoked.
/// </summary>
public sealed class DeviceSessions(BudgetDbContext db, TimeProvider time)
{
    /// <summary>
    /// After a rotation, the previous token is still accepted this long, issuing a fresh one. Covers a client
    /// that never received the new token (dropped connection) and retries. A copied token used inside this
    /// window goes unnoticed; outside it, it revokes the device.
    /// </summary>
    public static readonly TimeSpan ReuseGracePeriod = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Exchanges a device token for a new one. Returns null (without saying why) if the token is unknown,
    /// belongs to a revoked device or a deactivated member, or is a previous token used after the grace
    /// period, in which case the device is revoked.
    /// </summary>
    public async Task<DeviceSession?> RotateAsync(string? deviceToken, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(deviceToken))
        {
            return null;
        }

        var presented = DeviceTokens.Hash(deviceToken);
        var next = DeviceTokens.Generate();
        var nextHash = DeviceTokens.Hash(next);
        var now = time.GetUtcNow();

        // Normal case: the current token. One statement checks and rotates it, so two concurrent
        // sign-ins with the same token can't both rotate from it.
        var rotated = await QueryRotationAsync(db.Database.SqlQuery<RotatedDevice>($"""
            UPDATE devices
            SET previous_token_hash = token_hash, token_hash = {nextHash}, token_rotated_at = {now}, last_seen_at = {now}
            WHERE token_hash = {presented} AND revoked_at IS NULL
              AND EXISTS (SELECT 1 FROM members WHERE members.id = devices.member_id AND members.deactivated_at IS NULL)
            RETURNING id AS device_id, member_id,
                      (SELECT role FROM members WHERE members.id = devices.member_id) AS role
            """), cancellationToken);

        // A retry with the previous token shortly after a rotation: issue a fresh token. The one from the
        // rotation the client never received stops working.
        rotated ??= await QueryRotationAsync(db.Database.SqlQuery<RotatedDevice>($"""
            UPDATE devices
            SET token_hash = {nextHash}, token_rotated_at = {now}, last_seen_at = {now}
            WHERE previous_token_hash = {presented} AND token_rotated_at > {now - ReuseGracePeriod} AND revoked_at IS NULL
              AND EXISTS (SELECT 1 FROM members WHERE members.id = devices.member_id AND members.deactivated_at IS NULL)
            RETURNING id AS device_id, member_id,
                      (SELECT role FROM members WHERE members.id = devices.member_id) AS role
            """), cancellationToken);

        if (rotated is not null)
        {
            return new DeviceSession(rotated.DeviceId, rotated.MemberId, EnumColumns.Parse<MemberRole>(rotated.Role), next);
        }

        // A previous token after the grace period: it was copied. Revoke the device.
        await db.Database.ExecuteSqlAsync(
            $"UPDATE devices SET revoked_at = {now} WHERE previous_token_hash = {presented} AND revoked_at IS NULL",
            cancellationToken);
        return null;
    }

    private static async Task<RotatedDevice?> QueryRotationAsync(IQueryable<RotatedDevice> rotation, CancellationToken cancellationToken) =>
        (await rotation.ToListAsync(cancellationToken)).SingleOrDefault();

    /// <summary>A row returned by a rotation statement (columns are snake_case, like every table).</summary>
    internal sealed class RotatedDevice
    {
        public Guid DeviceId { get; set; }

        public Guid MemberId { get; set; }

        public string Role { get; set; } = "";
    }
}
