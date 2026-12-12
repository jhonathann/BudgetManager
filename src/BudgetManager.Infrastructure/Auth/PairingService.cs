using BudgetManager.Domain.Members;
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
    public async Task<IssuedPairingCode> IssueAsync(Guid memberId, Guid? createdBy, CancellationToken cancellationToken)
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
    /// Pairs a device if the code is valid, unused, unexpired and belongs to an active member; otherwise
    /// returns null without saying why. The code is claimed atomically, so it works exactly once even
    /// when two devices try it at the same moment.
    /// </summary>
    public async Task<PairedDevice?> RedeemAsync(string? typedCode, string deviceName, DevicePlatform platform, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceName);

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
        var claimedFor = await _db.Database.SqlQuery<Guid>($"""
            UPDATE pairing_codes SET used_at = {now}
            WHERE code_hash = {hash} AND used_at IS NULL AND expires_at > {now}
              AND EXISTS (SELECT 1 FROM members
                          WHERE members.id = pairing_codes.member_id AND members.deactivated_at IS NULL)
            RETURNING member_id AS "Value"
            """).ToListAsync(cancellationToken);
        if (claimedFor.Count == 0)
        {
            return null;
        }

        var memberId = claimedFor[0];

        var token = DeviceTokens.Generate();
        var device = new Device
        {
            MemberId = memberId,
            Name = deviceName.Trim(),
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

    internal static bool IsCodeCollision(DbUpdateException error) =>
        error.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "ix_pairing_codes_code_hash" };
}
