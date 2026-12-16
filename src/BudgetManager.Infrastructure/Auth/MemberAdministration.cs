using BudgetManager.Contracts.Auth;
using BudgetManager.Domain.Members;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace BudgetManager.Infrastructure.Auth;

/// <summary>An administration request that can't be carried out; the message is safe to show the operator.</summary>
public class MemberAdministrationException(string message) : Exception(message);

/// <summary>The member or device doesn't exist.</summary>
public sealed class MemberNotFoundException(string message) : MemberAdministrationException(message);

/// <summary>
/// Member administration (D15), used by the API and the admin tool. Reads for a screen return its response
/// records directly (D25).
/// </summary>
public sealed class MemberAdministration(BudgetDbContext db, PairingService pairing, TimeProvider time)
{
    public const int MaxNameLength = 100;

    /// <summary>Arbitrary constant identifying the bootstrap lock (PostgreSQL advisory lock).</summary>
    private const long BootstrapLockKey = 0x4275_6467_6574_4D67;

    /// <summary>Creates the first admin and a pairing code for their device. Refuses once an admin exists.</summary>
    public Task<IssuedPairingCode> BootstrapAdminAsync(string name, CancellationToken cancellationToken) =>
        CreateMemberAsync(name, MemberRole.Admin, async () =>
        {
            // Two bootstraps at once: the second waits here until the first commits, then sees its admin.
            await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({BootstrapLockKey})", cancellationToken);
            if (await db.Members.AnyAsync(m => m.Role == MemberRole.Admin, cancellationToken))
            {
                throw new MemberAdministrationException("An admin already exists. Use add-member or pair-device instead.");
            }
        }, createdBy: null, createdByDeviceId: null, cancellationToken);

    /// <summary>Creates a family member and a pairing code for their device.</summary>
    public Task<IssuedPairingCode> AddMemberAsync(string name, CancellationToken cancellationToken) =>
        AddMemberAsync(name, createdBy: null, createdByDeviceId: null, cancellationToken);

    /// <summary>Creates a family member and a pairing code for their device, recording which admin and device issued it.</summary>
    public Task<IssuedPairingCode> AddMemberAsync(string name, Guid? createdBy, Guid? createdByDeviceId, CancellationToken cancellationToken) =>
        CreateMemberAsync(name, MemberRole.Member, checkFirst: null, createdBy, createdByDeviceId, cancellationToken);

    /// <summary>Issues a pairing code for another device of an active member (from the app, by an admin).</summary>
    public async Task<IssuedPairingCode> IssueCodeForMemberAsync(Guid memberId, Guid createdBy, Guid? createdByDeviceId, CancellationToken cancellationToken)
    {
        var member = await db.Members.AsNoTracking().SingleOrDefaultAsync(m => m.Id == memberId, cancellationToken)
            ?? throw new MemberNotFoundException("No such member.");
        if (member.DeactivatedAt is not null)
        {
            throw new MemberAdministrationException($"'{member.DisplayName}' is deactivated.");
        }

        return await pairing.IssueAsync(memberId, createdBy, createdByDeviceId, cancellationToken);
    }

    /// <summary>Everyone and their devices, for the admin's Devices view.</summary>
    public async Task<IReadOnlyList<MemberResponse>> ListMembersAsync(CancellationToken cancellationToken)
    {
        var members = await db.Members.AsNoTracking().OrderBy(m => m.DisplayName).ToListAsync(cancellationToken);
        var allDevices = await db.Devices.AsNoTracking().OrderBy(d => d.CreatedAt).ToListAsync(cancellationToken);
        var issuers = await PairedByAsync(allDevices, cancellationToken);
        var devices = allDevices.ToLookup(d => d.MemberId);
        return [.. members.Select(m => new MemberResponse(m.Id, m.DisplayName, m.Role, m.DeactivatedAt, [.. devices[m.Id].Select(d => Response(d, issuers))]))];
    }

    /// <summary>A member by id. Callers pass an id from a validated access token, so it exists.</summary>
    public Task<Member> GetMemberAsync(Guid memberId, CancellationToken cancellationToken) =>
        db.Members.AsNoTracking().SingleAsync(m => m.Id == memberId, cancellationToken);

    /// <summary>One member's own devices.</summary>
    public async Task<IReadOnlyList<DeviceResponse>> ListDevicesAsync(Guid memberId, CancellationToken cancellationToken)
    {
        var devices = await db.Devices.AsNoTracking().Where(d => d.MemberId == memberId).OrderBy(d => d.CreatedAt).ToListAsync(cancellationToken);
        var issuers = await PairedByAsync(devices, cancellationToken);
        return [.. devices.Select(d => Response(d, issuers))];
    }

    /// <summary>
    /// Revokes a device: it can no longer sign in, and its access tokens stop working immediately. The device the
    /// request comes from can't be revoked this way, so an admin can't lock themselves out of the app by mistake.
    /// </summary>
    public async Task RevokeDeviceAsync(Guid deviceId, Guid? actingDeviceId, CancellationToken cancellationToken)
    {
        if (deviceId == actingDeviceId)
        {
            throw new MemberAdministrationException("You can't revoke the device you're using.");
        }

        if (!await db.Devices.AnyAsync(d => d.Id == deviceId, cancellationToken))
        {
            throw new MemberNotFoundException("No such device.");
        }

        // Already revoked devices keep their original time and reason.
        var now = time.GetUtcNow();
        await db.Devices.Where(d => d.Id == deviceId).RevokeAsync(now, RevocationReason.Admin, cancellationToken);
    }

    /// <summary>
    /// Deactivates a member and revokes all their devices, together. An admin can't deactivate themselves, so
    /// at least one active admin always remains.
    /// </summary>
    public async Task DeactivateMemberAsync(Guid memberId, Guid actingAdminId, CancellationToken cancellationToken)
    {
        if (memberId == actingAdminId)
        {
            throw new MemberAdministrationException("You can't deactivate yourself.");
        }

        if (!await db.Members.AnyAsync(m => m.Id == memberId, cancellationToken))
        {
            throw new MemberNotFoundException("No such member.");
        }

        var now = time.GetUtcNow();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockAdminsAsync(actingAdminId, cancellationToken);
        await db.Members.Where(m => m.Id == memberId && m.DeactivatedAt == null)
            .ExecuteUpdateAsync(set => set.SetProperty(m => m.DeactivatedAt, now), cancellationToken);
        await db.Devices.Where(d => d.MemberId == memberId).RevokeAsync(now, RevocationReason.Admin, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>
    /// Makes a member an admin, or an ordinary member again (D15). An admin can't change their own role, so at
    /// least one admin always remains; a deactivated member's role can't change.
    /// </summary>
    public async Task SetRoleAsync(Guid memberId, MemberRole role, Guid actingAdminId, CancellationToken cancellationToken)
    {
        if (memberId == actingAdminId)
        {
            throw new MemberAdministrationException("You can't change your own role.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockAdminsAsync(actingAdminId, cancellationToken);
        var member = await db.Members.AsNoTracking().SingleOrDefaultAsync(m => m.Id == memberId, cancellationToken)
            ?? throw new MemberNotFoundException("No such member.");
        await ChangeRoleAsync(member, role, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>
    /// The server tool's way to change a role, by name (for example after the only admin lost their devices). It
    /// refuses to leave no active admin.
    /// </summary>
    public async Task SetRoleAsync(string name, MemberRole role, CancellationToken cancellationToken)
    {
        var displayName = ValidName(name);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockAdminsAsync(actingAdminId: null, cancellationToken);
        var member = await db.Members.AsNoTracking().SingleOrDefaultAsync(m => m.DisplayName == displayName, cancellationToken)
            ?? throw new MemberAdministrationException($"No member is named '{displayName}'.");
        if (role == MemberRole.Member && member.Role == MemberRole.Admin
            && !await db.Members.AnyAsync(m => m.Id != member.Id && m.Role == MemberRole.Admin && m.DeactivatedAt == null, cancellationToken))
        {
            throw new MemberAdministrationException($"'{displayName}' is the only admin: make someone else an admin first.");
        }

        await ChangeRoleAsync(member, role, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>The member as read just now (not a tracked copy, which may predate a deactivation), then updated.</summary>
    private async Task ChangeRoleAsync(Member member, MemberRole role, CancellationToken cancellationToken)
    {
        if (member.DeactivatedAt is not null)
        {
            throw new MemberAdministrationException($"'{member.DisplayName}' is deactivated.");
        }

        await db.Members.Where(m => m.Id == member.Id).ExecuteUpdateAsync(set => set.SetProperty(m => m.Role, role), cancellationToken);
    }

    /// <summary>
    /// Locks the active admins until the transaction ends, so two admins changing each other's role or
    /// deactivating each other at once take turns, and the second sees the first's change: an admin who is no
    /// longer one is refused. Together with "not yourself", at least one active admin always remains.
    /// </summary>
    private async Task LockAdminsAsync(Guid? actingAdminId, CancellationToken cancellationToken)
    {
        await db.Database.ExecuteSqlAsync(
            $"SELECT id FROM members WHERE role = 'admin' AND deactivated_at IS NULL FOR UPDATE", cancellationToken);
        if (actingAdminId is { } admin
            && !await db.Members.AnyAsync(m => m.Id == admin && m.Role == MemberRole.Admin && m.DeactivatedAt == null, cancellationToken))
        {
            throw new MemberAdministrationException("You're no longer an admin.");
        }
    }

    /// <summary>
    /// For each of these devices' pairing codes, the admin device that issued it (null for the server tool).
    /// Every code id is present: the foreign key keeps a code as long as a device points to it.
    /// </summary>
    private async Task<Dictionary<Guid, Guid?>> PairedByAsync(List<Device> devices, CancellationToken cancellationToken)
    {
        var codeIds = devices.Where(d => d.PairingCodeId is not null).Select(d => d.PairingCodeId!.Value).ToList();
        return await db.PairingCodes.AsNoTracking().Where(p => codeIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.CreatedByDeviceId, cancellationToken);
    }

    private static DeviceResponse Response(Device d, Dictionary<Guid, Guid?> issuers) =>
        new(d.Id, d.Name, d.Platform, d.CreatedAt, d.LastSeenAt, d.RevokedAt, d.RevokedReason, d.RepeatedSignInAt,
            d.PairingCodeId is { } code ? issuers[code] : null); // null: paired before codes were linked

    /// <summary>Issues a new pairing code for an existing, active member (e.g. a second device).</summary>
    public async Task<IssuedPairingCode> IssueCodeForAsync(string name, CancellationToken cancellationToken)
    {
        var displayName = ValidName(name);
        var member = await db.Members.SingleOrDefaultAsync(m => m.DisplayName == displayName, cancellationToken)
            ?? throw new MemberAdministrationException($"No member is named '{displayName}'.");
        if (member.DeactivatedAt is not null)
        {
            throw new MemberAdministrationException($"'{displayName}' is deactivated.");
        }

        return await pairing.IssueAsync(member.Id, createdBy: null, cancellationToken);
    }

    /// <summary>A save failed because another member already has this name (e.g. two add-member runs at once).</summary>
    internal static bool IsDuplicateName(DbUpdateException error) =>
        error.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "ix_members_display_name" };

    private async Task<IssuedPairingCode> CreateMemberAsync(string name, MemberRole role, Func<Task>? checkFirst, Guid? createdBy, Guid? createdByDeviceId, CancellationToken cancellationToken)
    {
        var displayName = ValidName(name);

        // Member and code are created together, or not at all.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (checkFirst is not null)
        {
            await checkFirst();
        }

        if (await db.Members.AnyAsync(m => m.DisplayName == displayName, cancellationToken))
        {
            throw new MemberAdministrationException($"A member named '{displayName}' already exists.");
        }

        var member = new Member { DisplayName = displayName, Role = role, CreatedAt = time.GetUtcNow() };
        db.Members.Add(member);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            var issued = await pairing.IssueAsync(member.Id, createdBy, createdByDeviceId, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return issued;
        }
        catch (DbUpdateException error) when (IsDuplicateName(error))
        {
            db.Entry(member).State = EntityState.Detached;
            throw new MemberAdministrationException($"A member named '{displayName}' already exists.");
        }
        catch
        {
            // The transaction rolls back; don't leave a member tracked that was never saved.
            db.Entry(member).State = EntityState.Detached;
            throw;
        }
    }

    private static string ValidName(string name)
    {
        var trimmed = name?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > MaxNameLength)
        {
            throw new MemberAdministrationException($"A member name needs 1 to {MaxNameLength} characters.");
        }

        return trimmed;
    }
}
