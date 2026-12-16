using BudgetManager.Domain.Members;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BudgetManager.Infrastructure.Auth;

/// <summary>A signed-in device: who it belongs to, and the device token to use next (returned only here, once).</summary>
public sealed record DeviceSession(Guid DeviceId, Guid MemberId, MemberRole Role, string DeviceToken);

/// <summary>
/// A device's session (D15): signing in by device token rotation with reuse detection (pending tokens and
/// token families), signing out, and whether a device may still be used.
/// <list type="bullet">
/// <item>Each sign-in returns a <b>pending</b> token. The current token keeps working until the pending one is
/// used for the first time, so a lost response (killed app, dropped connection) never locks a device out.</item>
/// <item>Using the pending token promotes it to current and retires the old current token.</item>
/// <item>Signing in with the current token again replaces any unused pending token, which is retired.</item>
/// <item>A retired token presented again was copied: the device is revoked, whenever that happens.</item>
/// <item>A device unused for longer than <see cref="Device.IdleLimit"/> is revoked instead of signed in.</item>
/// </list>
/// Clients must run only one sign-in at a time per device.
/// </summary>
public sealed partial class DeviceSessions(BudgetDbContext db, TimeProvider time, ILogger<DeviceSessions> logger)
{
    /// <summary>
    /// Exchanges a device token for the next one. Returns null, without saying why, if the token is malformed or
    /// unknown, if its device is revoked or its member deactivated, if it is a retired token, or if the device
    /// was idle too long; in the last two cases the device is revoked.
    /// </summary>
    public async Task<DeviceSession?> RotateAsync(string? deviceToken, CancellationToken cancellationToken)
    {
        if (!DeviceTokens.IsWellFormed(deviceToken))
        {
            return null;
        }

        var presented = DeviceTokens.Hash(deviceToken!);
        var now = time.GetUtcNow();

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Lock the device whose current or pending token this is. A concurrent sign-in for the same device waits
        // here and then reads the device as the first one left it. From here until a reuse is recorded, the
        // caller disconnecting must not cancel the work, or a revocation could be skipped (CancellationToken.None).
        var device = await SingleAsync(db.Database.SqlQuery<LockedDevice>($"""
            SELECT d.id AS device_id, d.member_id, d.token_hash, d.pending_token_hash, d.token_rotated_at,
                   COALESCE(d.last_seen_at, d.created_at) AS last_active,
                   (d.revoked_at IS NULL AND m.deactivated_at IS NULL) AS usable, m.role
            FROM devices d JOIN members m ON m.id = d.member_id
            WHERE d.token_hash = {presented} OR d.pending_token_hash = {presented}
            FOR UPDATE OF d
            """), CancellationToken.None);

        if (device is null)
        {
            return await HandleUnknownOrRetiredAsync(presented, now, transaction);
        }

        if (!device.Usable)
        {
            return null;
        }

        if (now - device.LastActive > Device.IdleLimit)
        {
            // The same rule as the hourly sweep (IdleDevices), applied here too so it holds between sweeps.
            await db.Database.ExecuteSqlAsync(
                $"UPDATE devices SET revoked_at = {now}, revoked_reason = 'idle' WHERE id = {device.DeviceId}",
                CancellationToken.None);
            await transaction.CommitAsync(CancellationToken.None);
            IdleDevices.LogRevokedIdle(logger, device.DeviceId, device.MemberId, now - device.LastActive);
            return null;
        }

        var next = DeviceTokens.Generate();
        var nextHash = DeviceTokens.Hash(next);
        var presentedPending = device.PendingTokenHash is not null && presented.AsSpan().SequenceEqual(device.PendingTokenHash);

        // First use of the pending token: it becomes current, and the old current token is retired.
        // Current token again: any unused pending token is replaced and retired (its response was lost, or
        // someone else is using this token; either way it must never work again).
        var retire = presentedPending ? device.TokenHash : device.PendingTokenHash;
        var current = presentedPending ? presented : device.TokenHash;

        // The current token again while a newer token is unused: a lost response, or a copied token (the one case
        // pending tokens can't tell apart, D15). Record it so the Devices view can show it, and log it.
        var repeated = !presentedPending && device.PendingTokenHash is not null;

        await db.Database.ExecuteSqlAsync($"""
            UPDATE devices
            SET token_hash = {current}, pending_token_hash = {nextHash}, token_rotated_at = {now}, last_seen_at = {now},
                repeated_sign_in_at = CASE WHEN {repeated} THEN {now} ELSE repeated_sign_in_at END
            WHERE id = {device.DeviceId}
            """, cancellationToken);
        if (retire is not null)
        {
            db.RetiredDeviceTokens.Add(new RetiredDeviceToken { TokenHash = retire, DeviceId = device.DeviceId, RetiredAt = now });
            await db.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        if (repeated)
        {
            LogRepeatedSignIn(logger, device.DeviceId, device.MemberId, now - device.TokenRotatedAt);
        }

        return new DeviceSession(device.DeviceId, device.MemberId, EnumColumns.Parse<MemberRole>(device.Role), next);
    }

    /// <summary>
    /// Signs a device out for good (D15): it is revoked (<c>signed_out</c>), so its tokens stop working at once and
    /// coming back takes a new pairing code. A device already revoked keeps its original time and reason. It
    /// doesn't stop when the caller does: "Cerrar sesión" then closing the tab must still sign the device out.
    /// </summary>
    public async Task SignOutAsync(Guid deviceId)
    {
        var now = time.GetUtcNow();
        var signedOut = await db.Devices.Where(d => d.Id == deviceId).RevokeAsync(now, RevocationReason.SignedOut, CancellationToken.None);
        if (signedOut > 0)
        {
            LogSignedOut(logger, deviceId);
        }
    }

    /// <summary>
    /// The current role of a device's member, or null if the device is revoked or unknown, or its member
    /// deactivated. Checked on every request against the access token's role, so revocation, deactivation and a
    /// role change take effect immediately (D15); a client whose token is refused signs in again and gets the new role.
    /// </summary>
    public Task<MemberRole?> ActiveRoleAsync(Guid deviceId, CancellationToken cancellationToken) =>
        db.Devices.Where(d => d.Id == deviceId && d.RevokedAt == null)
            .Join(db.Members.Where(m => m.DeactivatedAt == null), d => d.MemberId, m => m.Id, (d, m) => (MemberRole?)m.Role)
            .SingleOrDefaultAsync(cancellationToken);

    private async Task<DeviceSession?> HandleUnknownOrRetiredAsync(
        byte[] presented, DateTimeOffset now, Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction)
    {
        var retired = await SingleAsync(db.Database.SqlQuery<RetiredLookup>($"""
            SELECT r.device_id, d.member_id, r.retired_at, (d.revoked_at IS NULL AND m.deactivated_at IS NULL) AS usable
            FROM device_retired_tokens r
            JOIN devices d ON d.id = r.device_id
            JOIN members m ON m.id = d.member_id
            WHERE r.token_hash = {presented}
            """), CancellationToken.None);

        if (retired is { Usable: true })
        {
            // A retired token came back: it was copied. Revoke the device even if this caller has gone away,
            // so detection never depends on the request staying connected.
            var revoked = await db.Database.ExecuteSqlAsync($"""
                UPDATE devices SET revoked_at = {now}, revoked_reason = 'token_reuse'
                WHERE id = {retired.DeviceId} AND revoked_at IS NULL
                """, CancellationToken.None);
            await transaction.CommitAsync(CancellationToken.None);

            // Zero rows: someone else revoked it a moment ago (e.g. a simultaneous attempt). Log only once.
            if (revoked == 1)
            {
                LogRevokedForReuse(logger, retired.DeviceId, retired.MemberId, now - retired.RetiredAt);
            }
        }

        // Unknown, already inactive, or just revoked: the same answer every time.
        return null;
    }

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Device {DeviceId} of member {MemberId} signed in again with its current token while a newer token issued {SinceIssued} ago was unused. Expected after a lost response; otherwise the token may have been copied.")]
    private static partial void LogRepeatedSignIn(ILogger logger, Guid deviceId, Guid memberId, TimeSpan sinceIssued);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Device {DeviceId} of member {MemberId} was revoked: a replaced device token was presented again, {SinceRetired} after it was replaced. It was copied, or two sign-ins ran at once.")]
    private static partial void LogRevokedForReuse(ILogger logger, Guid deviceId, Guid memberId, TimeSpan sinceRetired);

    [LoggerMessage(Level = LogLevel.Information, Message = "Device {DeviceId} signed out and was revoked.")]
    private static partial void LogSignedOut(ILogger logger, Guid deviceId);

    private static async Task<T?> SingleAsync<T>(IQueryable<T> query, CancellationToken cancellationToken)
        where T : class =>
        (await query.ToListAsync(cancellationToken)).SingleOrDefault();

    /// <summary>The device row locked for a sign-in (columns are snake_case, like every table).</summary>
    internal sealed class LockedDevice
    {
        public Guid DeviceId { get; set; }

        public Guid MemberId { get; set; }

        public byte[] TokenHash { get; set; } = [];

        public byte[]? PendingTokenHash { get; set; }

        public DateTimeOffset TokenRotatedAt { get; set; }

        public DateTimeOffset LastActive { get; set; }

        public bool Usable { get; set; }

        public string Role { get; set; } = "";
    }

    /// <summary>A retired token's device and member, when it was retired, and whether the device can still sign in.</summary>
    internal sealed class RetiredLookup
    {
        public Guid DeviceId { get; set; }

        public Guid MemberId { get; set; }

        public DateTimeOffset RetiredAt { get; set; }

        public bool Usable { get; set; }
    }
}
