using BudgetManager.Domain.Members;
using BudgetManager.Domain.Refusals;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace BudgetManager.Infrastructure.Auth;

/// <summary>A code shown once to the admin: canonical form for display (<c>K7QM-2XPF</c>) and its expiry.</summary>
public sealed record IssuedPairingCode(string Code, DateTimeOffset ExpiresAt, Guid MemberId);

/// <summary>A newly paired device and its token. The token is returned only here, once.</summary>
public sealed record PairedDevice(Guid DeviceId, Guid MemberId, string DeviceToken);

/// <summary>Issues one-time pairing codes and exchanges them for device tokens (D15).</summary>
public sealed class PairingService
{
    private const int MaxIssueAttempts = 3;

    private readonly BudgetDbContext _db;
    private readonly PairingCodeHasher _hasher;
    private readonly TimeProvider _time;
    private readonly Func<string> _generateCode;

    public PairingService(BudgetDbContext db, PairingCodeHasher hasher, TimeProvider time)
        : this(db, hasher, time, PairingCodes.Generate)
    {
    }

    /// <summary>Lets tests force code collisions.</summary>
    internal PairingService(BudgetDbContext db, PairingCodeHasher hasher, TimeProvider time, Func<string> generateCode)
    {
        _db = db;
        _hasher = hasher;
        _time = time;
        _generateCode = generateCode;
    }

    /// <summary>
    /// Creates a code for an active member. Saves immediately; when called inside the caller's
    /// transaction, it becomes part of it.
    /// </summary>
    public Task<IssuedPairingCode> IssueAsync(Guid memberId, Guid? createdBy, CancellationToken cancellationToken) =>
        IssueAsync(memberId, createdBy, createdByDeviceId: null, cancellationToken);

    /// <summary>Creates a code, also recording which admin device issued it (audit trail).</summary>
    public async Task<IssuedPairingCode> IssueAsync(Guid memberId, Guid? createdBy, Guid? createdByDeviceId, CancellationToken cancellationToken)
    {
        var now = _time.GetUtcNow();
        var expiresAt = now + PairingCodes.Lifetime;

        for (var attempt = 1; ; attempt++)
        {
            var code = _generateCode();
            var pairingCode = new PairingCode
            {
                MemberId = memberId,
                CreatedBy = createdBy,
                CreatedByDeviceId = createdByDeviceId,
                CodeHash = _hasher.Hash(code),
                ExpiresAt = expiresAt,
                CreatedAt = now,
            };
            _db.PairingCodes.Add(pairingCode);

            try
            {
                await _db.SaveChangesAsync(cancellationToken);
                return new IssuedPairingCode(PairingCodes.Format(code), expiresAt, memberId);
            }
            catch (DbUpdateException error) when (IsCodeCollision(error) && attempt < MaxIssueAttempts)
            {
                // Another unused code has the same value (about 1 in 10^12). Try a fresh one.
                _db.Entry(pairingCode).State = EntityState.Detached;
            }
            catch
            {
                // Don't leave the failed code tracked, or a later SaveChanges would try to insert it again.
                _db.Entry(pairingCode).State = EntityState.Detached;
                throw;
            }
        }
    }

    /// <summary>
    /// Pairs a device if the code is valid, unused, unexpired and belongs to an active member, and the admin who
    /// issued it (if any) is still an active admin on an unrevoked device; otherwise returns null without saying
    /// why. The code is claimed atomically, so it works exactly once even when two devices try it at the same
    /// moment. A device name that breaks the name rule is refused (<see cref="Names"/>) before the code is looked at.
    /// </summary>
    public async Task<PairedDevice?> RedeemAsync(string? typedCode, string? deviceName, DevicePlatform platform, CancellationToken cancellationToken)
    {
        var name = Names.Valid(deviceName, field: "deviceName", what: "device name");

        var code = PairingCodes.Normalize(typedCode);
        if (code is null)
        {
            return null;
        }

        var hash = _hasher.Hash(code);
        var now = _time.GetUtcNow();

        await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);

        // One statement finds and claims the code, so there is no gap between "is it unused?" and "use
        // it". A concurrent redeem of the same code waits on the row lock, then sees used_at already set
        // and claims nothing. (Interpolated values are sent as parameters, not pasted into the SQL.)
        var claimed = (await _db.Database.SqlQuery<ClaimedCode>($"""
            UPDATE pairing_codes SET used_at = {now}
            WHERE code_hash = {hash} AND used_at IS NULL AND expires_at > {now}
              AND EXISTS (SELECT 1 FROM members
                          WHERE members.id = pairing_codes.member_id AND members.deactivated_at IS NULL)
            RETURNING id, member_id, created_by, created_by_device_id
            """).ToListAsync(cancellationToken)).SingleOrDefault();
        if (claimed is null)
        {
            return null;
        }

        var memberId = claimed.MemberId;

        // Hold the member and the code's issuer (shared locks, in id order like the admin lock), then the device that
        // issued it, until the device is saved. A concurrent deactivation, demotion of the issuer or revocation of
        // their device takes turns with this pairing: if it got there first, this pairing sees it below and stops;
        // if not, it waits, and a deactivation then revokes the new device too. A demoted or deactivated admin's, or
        // a revoked device's, unused codes stop working this way, without touching the codes (D15).
        var issuer = claimed.CreatedBy ?? memberId;
        var held = await _db.Database.SqlQuery<HeldMember>(
            $"SELECT id, role, deactivated_at FROM members WHERE id = {memberId} OR id = {issuer} ORDER BY id FOR SHARE").ToListAsync(cancellationToken);
        if (!held.Any(m => m.Id == memberId && m.DeactivatedAt is null)
            || (claimed.CreatedBy is not null && !held.Any(m => m.Id == issuer && m.Role == AdminRole && m.DeactivatedAt is null)))
        {
            return null;
        }

        if (claimed.CreatedByDeviceId is { } issuingDevice
            && (await _db.Database.SqlQuery<int>(
                $"SELECT 1 AS \"Value\" FROM devices WHERE id = {issuingDevice} AND revoked_at IS NULL FOR SHARE").ToListAsync(cancellationToken)).Count == 0)
        {
            return null;
        }

        var token = DeviceTokens.Generate();
        var device = new Device
        {
            MemberId = memberId,
            PairingCodeId = claimed.Id,
            Name = name,
            Platform = platform,
            TokenHash = DeviceTokens.Hash(token),
            TokenRotatedAt = now,
            LastSeenAt = now,
            CreatedAt = now,
        };
        _db.Devices.Add(device);
        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new PairedDevice(device.Id, memberId, token);
    }

    /// <summary>The code row claimed by a redeem (columns are snake_case, like every table).</summary>
    internal sealed class ClaimedCode
    {
        public Guid Id { get; set; }

        public Guid MemberId { get; set; }

        public Guid? CreatedBy { get; set; }

        public Guid? CreatedByDeviceId { get; set; }
    }

    /// <summary>A member row as locked by a redeem, read after any wait for a concurrent change.</summary>
    internal sealed class HeldMember
    {
        public Guid Id { get; set; }

        public required string Role { get; set; }

        public DateTimeOffset? DeactivatedAt { get; set; }
    }

    private static readonly string AdminRole = EnumColumns.ToSnakeCase(nameof(MemberRole.Admin));

    internal static bool IsCodeCollision(DbUpdateException error) =>
        error.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "ix_pairing_codes_code_hash" };
}
