using BudgetManager.Domain.Members;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BudgetManager.Infrastructure.Auth;

/// <summary>A signed-in device: who it belongs to, and its new device token (returned only here, once).</summary>
public sealed record DeviceSession(Guid DeviceId, Guid MemberId, MemberRole Role, string DeviceToken);

/// <summary>
/// Device token rotation with reuse detection (D15, "token families"). Every sign-in replaces the device's
/// token, and every replaced token is remembered. A replaced token that comes back after its grace period
/// was copied, so the device is revoked, however many rotations ago it was replaced.
/// </summary>
public sealed class DeviceSessions(BudgetDbContext db, TimeProvider time)
{
    /// <summary>
    /// A replaced token is still accepted this long after it was replaced, issuing a fresh token. Covers a
    /// client that never received its new token (a dropped or slow connection) and retries. The window is
    /// fixed from the moment of replacement and never extended. Clients must time out their sign-in request
    /// well within it (20 seconds) and run only one sign-in at a time per device.
    /// </summary>
    public static readonly TimeSpan ReuseGracePeriod = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Exchanges a device token for a new one. Returns null, without saying why, if the token is malformed or
    /// unknown, if its device is revoked or its member deactivated, or if it is a replaced token presented after
    /// its grace period. In that last case the device is revoked.
    /// </summary>
    public async Task<DeviceSession?> RotateAsync(string? deviceToken, CancellationToken cancellationToken)
    {
        if (!DeviceTokens.IsWellFormed(deviceToken))
        {
            return null;
        }

        var presented = DeviceTokens.Hash(deviceToken!);
        var next = DeviceTokens.Generate();
        var nextHash = DeviceTokens.Hash(next);
        var now = time.GetUtcNow();

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // 1. The device's current token: replace it and remember it. One statement checks and replaces, so two
        //    concurrent sign-ins with the same token can't both take this path.
        var rotated = await SingleAsync(db.Database.SqlQuery<Rotation>($"""
            UPDATE devices
            SET token_hash = {nextHash}, token_rotated_at = {now}, last_seen_at = {now}
            WHERE token_hash = {presented} AND revoked_at IS NULL
              AND EXISTS (SELECT 1 FROM members WHERE members.id = devices.member_id AND members.deactivated_at IS NULL)
            RETURNING id AS device_id, member_id, {presented} AS replaced_hash,
                      (SELECT role FROM members WHERE members.id = devices.member_id) AS role
            """), cancellationToken);

        if (rotated is null)
        {
            // 2. Not current: is it a token this device used before?
            var retired = await SingleAsync(db.Database.SqlQuery<RetiredLookup>($"""
                SELECT r.device_id, r.retired_at,
                       (d.revoked_at IS NULL AND m.deactivated_at IS NULL) AS usable
                FROM device_retired_tokens r
                JOIN devices d ON d.id = r.device_id
                JOIN members m ON m.id = d.member_id
                WHERE r.token_hash = {presented}
                """), cancellationToken);

            if (retired is null || !retired.Usable)
            {
                // Unknown, or the device/member is already inactive: refuse without revoking anything.
                return null;
            }

            if (retired.RetiredAt <= now - ReuseGracePeriod)
            {
                // A replaced token after its grace period: it was copied. Revoke the device.
                await db.Database.ExecuteSqlAsync($"UPDATE devices SET revoked_at = {now} WHERE id = {retired.DeviceId}", cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return null;
            }

            // 3. A retry inside the grace period: replace whatever the device's current token is now (the one the
            //    client never received) and remember it too, so it also triggers revocation if it ever comes back.
            rotated = await SingleAsync(db.Database.SqlQuery<Rotation>($"""
                UPDATE devices
                SET token_hash = {nextHash}, token_rotated_at = {now}, last_seen_at = {now}
                FROM (SELECT id, token_hash AS replaced_hash FROM devices WHERE id = {retired.DeviceId} FOR UPDATE) AS old
                WHERE devices.id = old.id
                RETURNING devices.id AS device_id, devices.member_id, old.replaced_hash,
                          (SELECT role FROM members WHERE members.id = devices.member_id) AS role
                """), cancellationToken);
        }

        db.RetiredDeviceTokens.Add(new RetiredDeviceToken { TokenHash = rotated!.ReplacedHash, DeviceId = rotated.DeviceId, RetiredAt = now });
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new DeviceSession(rotated.DeviceId, rotated.MemberId, EnumColumns.Parse<MemberRole>(rotated.Role), next);
    }

    private static async Task<T?> SingleAsync<T>(IQueryable<T> query, CancellationToken cancellationToken)
        where T : class =>
        (await query.ToListAsync(cancellationToken)).SingleOrDefault();

    /// <summary>A row returned by a rotation statement (columns are snake_case, like every table).</summary>
    internal sealed class Rotation
    {
        public Guid DeviceId { get; set; }

        public Guid MemberId { get; set; }

        public byte[] ReplacedHash { get; set; } = [];

        public string Role { get; set; } = "";
    }

    /// <summary>A retired token's device, when it was replaced, and whether the device can still sign in.</summary>
    internal sealed class RetiredLookup
    {
        public Guid DeviceId { get; set; }

        public DateTimeOffset RetiredAt { get; set; }

        public bool Usable { get; set; }
    }
}
