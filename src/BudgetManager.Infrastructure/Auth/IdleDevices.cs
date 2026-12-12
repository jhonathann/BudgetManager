using BudgetManager.Domain.Members;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BudgetManager.Infrastructure.Auth;

/// <summary>
/// Revokes devices unused for longer than <see cref="Device.IdleLimit"/> (D15), so a lost phone nobody revoked
/// doesn't stay paired forever. The API runs this every hour; sign-in applies the same rule in between.
/// </summary>
public sealed partial class IdleDevices(BudgetDbContext db, TimeProvider time, ILogger<IdleDevices> logger)
{
    /// <summary>Revokes every idle device (reason <c>idle</c>) and returns how many were revoked.</summary>
    public async Task<int> RevokeAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var cutoff = now - Device.IdleLimit;

        // A device never signed in counts from when it was paired.
        var revoked = await db.Database.SqlQuery<RevokedDevice>($"""
            UPDATE devices SET revoked_at = {now}, revoked_reason = 'idle'
            WHERE revoked_at IS NULL AND COALESCE(last_seen_at, created_at) < {cutoff}
            RETURNING id AS device_id, member_id, COALESCE(last_seen_at, created_at) AS last_active
            """).ToListAsync(cancellationToken);

        foreach (var device in revoked)
        {
            LogRevokedIdle(logger, device.DeviceId, device.MemberId, now - device.LastActive);
        }

        return revoked.Count;
    }

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Device {DeviceId} of member {MemberId} was revoked after {Idle} unused.")]
    internal static partial void LogRevokedIdle(ILogger logger, Guid deviceId, Guid memberId, TimeSpan idle);

    /// <summary>A device the sweep revoked (columns are snake_case, like every table).</summary>
    internal sealed class RevokedDevice
    {
        public Guid DeviceId { get; set; }

        public Guid MemberId { get; set; }

        public DateTimeOffset LastActive { get; set; }
    }
}
