using BudgetManager.Contracts;
using BudgetManager.Contracts.Auth;
using BudgetManager.Domain.Members;
using BudgetManager.Domain.Refusals;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace BudgetManager.Infrastructure.Auth;

/// <summary>
/// Member administration (D15), used by the API and the admin tool. Reads for a screen return its response
/// records directly (D25).
/// </summary>
public sealed class MemberAdministration(BudgetDbContext db, PairingService pairing, TimeProvider time)
{
    /// <summary>The request field a member's name comes from, for refusals, as spelled on the wire.</summary>
    private static readonly string NameField = ContractJson.FieldName(nameof(AddMemberRequest.DisplayName));
    private static readonly string ColorField = ContractJson.FieldName(nameof(MemberColorRequest.Color));

    /// <summary>Arbitrary constant identifying the bootstrap lock (PostgreSQL advisory lock).</summary>
    private const long BootstrapLockKey = 0x4275_6467_6574_4D67;

    /// <summary>Creates the first admin and a pairing code for their device. Refuses once an admin exists.</summary>
    public Task<IssuedPairingCode> BootstrapAdminAsync(string? name, CancellationToken cancellationToken) =>
        CreateMemberAsync(name, MemberRole.Admin, async () =>
        {
            // Two bootstraps at once: the second waits here until the first commits, then sees its admin.
            await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({BootstrapLockKey})", cancellationToken);
            if (await db.Members.AnyAsync(m => m.Role == MemberRole.Admin, cancellationToken))
            {
                throw new ConflictException("An admin already exists. Use add-member or pair-device instead.");
            }
        }, createdBy: null, createdByDeviceId: null, cancellationToken);

    /// <summary>Creates a family member and a pairing code for their device (server tool).</summary>
    public Task<IssuedPairingCode> AddMemberAsync(string? name, CancellationToken cancellationToken) =>
        CreateMemberAsync(name, MemberRole.Member, checkFirst: null, createdBy: null, createdByDeviceId: null, cancellationToken);

    /// <summary>
    /// Creates a family member and a pairing code for their device, from the app: the admin and device that
    /// issued it are recorded, and must still be an active admin and an unrevoked device.
    /// </summary>
    public Task<IssuedPairingCode> AddMemberAsync(string? name, Guid createdBy, Guid? createdByDeviceId, CancellationToken cancellationToken) =>
        CreateMemberAsync(name, MemberRole.Member, () => LockAdminsAsync(createdBy, createdByDeviceId, target: null, cancellationToken),
            createdBy, createdByDeviceId, cancellationToken);

    /// <summary>Issues a pairing code for another device of an active member (from the app, by an admin).</summary>
    public async Task<IssuedPairingCode> IssueCodeForMemberAsync(Guid memberId, Guid createdBy, Guid? createdByDeviceId, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockAdminsAsync(createdBy, createdByDeviceId, target: null, cancellationToken);
        RefuseIfDeactivated(await MemberByIdAsync(memberId, cancellationToken));
        var issued = await pairing.IssueAsync(memberId, createdBy, createdByDeviceId, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return issued;
    }

    /// <summary>Everyone and their devices, for the admin's Devices view.</summary>
    public async Task<IReadOnlyList<MemberResponse>> ListMembersAsync(CancellationToken cancellationToken)
    {
        var members = await db.Members.AsNoTracking().OrderBy(m => m.DisplayName).ToListAsync(cancellationToken);
        var allDevices = await db.Devices.AsNoTracking().OrderBy(d => d.CreatedAt).ToListAsync(cancellationToken);
        var issuers = await PairedByAsync(allDevices, cancellationToken);
        var devices = allDevices.ToLookup(d => d.MemberId);
        return [.. members.Select(m => new MemberResponse(m.Id, m.DisplayName, m.Role, m.DeactivatedAt, [.. devices[m.Id].Select(d => Response(d, issuers))], m.Color))];
    }

    /// <summary>The family, by name, as every screen may show it (who earned an income, who logged a movement).</summary>
    public async Task<IReadOnlyList<FamilyMemberResponse>> ListFamilyAsync(CancellationToken cancellationToken) =>
        await db.Members.AsNoTracking().OrderBy(m => m.DisplayName)
            .Select(m => new FamilyMemberResponse(m.Id, m.DisplayName, m.DeactivatedAt == null, m.Color)).ToListAsync(cancellationToken);

    /// <summary>
    /// Sets a member's colour, one of <see cref="MemberColors.Palette"/> (any of them, even one another member has); any
    /// other is refused naming the field. For the signed-in member's own (#91: each member their own); an admin sets
    /// another's with <see cref="SetMemberColorAsync"/>.
    /// </summary>
    public async Task SetOwnColorAsync(Guid memberId, string? color, CancellationToken cancellationToken)
    {
        var stored = MemberColors.Valid(color, ColorField);
        await StoreColorAsync(memberId, stored, cancellationToken);
    }

    /// <summary>
    /// Sets an active member's colour from Familia, by an admin (#91), as <see cref="SetOwnColorAsync"/> checks it. Like
    /// every admin action it takes its turn and checks the admin first; an unknown member is refused (404), and so is a
    /// deactivated one (409: their colour stays as their past entries show it).
    /// </summary>
    public async Task SetMemberColorAsync(Guid memberId, string? color, Guid actingAdminId, Guid? actingDeviceId, CancellationToken cancellationToken)
    {
        var stored = MemberColors.Valid(color, ColorField);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockAdminsAsync(actingAdminId, actingDeviceId, target: memberId, cancellationToken);
        RefuseIfDeactivated(await MemberByIdAsync(memberId, cancellationToken));
        await StoreColorAsync(memberId, stored, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private Task<int> StoreColorAsync(Guid memberId, string color, CancellationToken cancellationToken) =>
        db.Members.Where(m => m.Id == memberId).ExecuteUpdateAsync(set => set.SetProperty(m => m.Color, color), cancellationToken);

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
    public async Task RevokeDeviceAsync(Guid deviceId, Guid actingAdminId, Guid? actingDeviceId, CancellationToken cancellationToken)
    {
        if (deviceId == actingDeviceId)
        {
            throw new ConflictException("You can't revoke the device you're using.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockAdminsAsync(actingAdminId, actingDeviceId, target: null, cancellationToken);
        if (!await db.Devices.AnyAsync(d => d.Id == deviceId, cancellationToken))
        {
            throw new NotFoundException("No such device.");
        }

        // Already revoked devices keep their original time and reason.
        await db.Devices.Where(d => d.Id == deviceId).RevokeAsync(time.GetUtcNow(), RevocationReason.Admin, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>Deactivates a member and revokes all their devices, together. An admin can't deactivate themselves.</summary>
    public async Task DeactivateMemberAsync(Guid memberId, Guid actingAdminId, Guid? actingDeviceId, CancellationToken cancellationToken)
    {
        if (memberId == actingAdminId)
        {
            throw new ConflictException("You can't deactivate yourself.");
        }

        var now = time.GetUtcNow();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockAdminsAsync(actingAdminId, actingDeviceId, target: memberId, cancellationToken);
        await RefuseRemovingLastAdminAsync(await MemberByIdAsync(memberId, cancellationToken), cancellationToken);
        await db.Members.Where(m => m.Id == memberId && m.DeactivatedAt == null)
            .ExecuteUpdateAsync(set => set.SetProperty(m => m.DeactivatedAt, now), cancellationToken);
        await db.Devices.Where(d => d.MemberId == memberId).RevokeAsync(now, RevocationReason.Admin, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>
    /// Makes a member an admin, or an ordinary member again (D15), from the app. An admin can't change their own
    /// role. Returns whether the role changed.
    /// </summary>
    public async Task<bool> SetRoleAsync(Guid memberId, MemberRole role, Guid actingAdminId, Guid? actingDeviceId, CancellationToken cancellationToken)
    {
        if (memberId == actingAdminId)
        {
            throw new ConflictException("You can't change your own role.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockAdminsAsync(actingAdminId, actingDeviceId, target: memberId, cancellationToken);
        var changed = await ApplyRoleChangeAsync(await MemberByIdAsync(memberId, cancellationToken), role, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return changed;
    }

    /// <summary>
    /// The server tool's way to change a role, by name (for example after the only admin lost their devices).
    /// Returns whether the role changed.
    /// </summary>
    public async Task<bool> SetRoleAsync(string? name, MemberRole role, CancellationToken cancellationToken)
    {
        var memberId = (await MemberByNameAsync(name, cancellationToken)).Id;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockAdminsAsync(target: memberId, cancellationToken);
        var changed = await ApplyRoleChangeAsync(await MemberByIdAsync(memberId, cancellationToken), role, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return changed;
    }

    /// <summary>
    /// The rules of a role change, then the change: a deactivated member's role can't change, and the last active
    /// admin can't stop being one. Pass a member read after <see cref="LockAdminsAsync(Guid?, CancellationToken)"/> locked it.
    /// Returns whether the role changed.
    /// </summary>
    private async Task<bool> ApplyRoleChangeAsync(Member member, MemberRole role, CancellationToken cancellationToken)
    {
        RefuseIfDeactivated(member);
        if (member.Role == role)
        {
            return false;
        }

        await RefuseRemovingLastAdminAsync(member, cancellationToken);
        await db.Members.Where(m => m.Id == member.Id).ExecuteUpdateAsync(set => set.SetProperty(m => m.Role, role), cancellationToken);
        return true;
    }

    /// <summary>
    /// At least one active admin always remains (D15): refuses when this member, about to be demoted or
    /// deactivated, is the only one. Run after <see cref="LockAdminsAsync(Guid?, CancellationToken)"/>.
    /// </summary>
    private async Task RefuseRemovingLastAdminAsync(Member member, CancellationToken cancellationToken)
    {
        if (member.Role == MemberRole.Admin && member.DeactivatedAt is null
            && !await db.Members.AnyAsync(m => m.Id != member.Id && m.Role == MemberRole.Admin && m.DeactivatedAt == null, cancellationToken))
        {
            throw new ConflictException($"'{member.DisplayName}' is the only admin: make someone else an admin first.");
        }
    }

    /// <summary>
    /// Locks the active admins, and the member the action will change (<paramref name="target"/>), until the
    /// transaction ends. Admin actions that could leave no usable admin then take turns (two admins demoting,
    /// deactivating or revoking each other at once), and each sees the one before. Every member row is locked in
    /// one statement, in id order, like pairing's shared locks, so these never deadlock with each other or with a
    /// pairing; device rows are only locked after member rows, everywhere. <c>NO KEY UPDATE</c> leaves inserts
    /// that only reference a member (their expenses, codes) unblocked.
    /// </summary>
    internal static FormattableString LockAdminsSql(Guid? target) =>
        $"SELECT id FROM members WHERE (role = 'admin' AND deactivated_at IS NULL) OR id = {target ?? Guid.Empty} ORDER BY id FOR NO KEY UPDATE";

    /// <inheritdoc cref="LockAdminsSql"/>
    private async Task LockAdminsAsync(Guid? target, CancellationToken cancellationToken) =>
        await db.Database.ExecuteSqlAsync(LockAdminsSql(target), cancellationToken);

    /// <summary>
    /// Locks the active admins (see <see cref="LockAdminsSql"/>), then checks again that the acting admin is still
    /// one, and their device still paired: an action that waited behind one that demoted, deactivated or revoked
    /// them is refused.
    /// </summary>
    private async Task LockAdminsAsync(Guid actingAdminId, Guid? actingDeviceId, Guid? target, CancellationToken cancellationToken)
    {
        await LockAdminsAsync(target, cancellationToken);
        if (!await db.Members.AnyAsync(m => m.Id == actingAdminId && m.Role == MemberRole.Admin && m.DeactivatedAt == null, cancellationToken))
        {
            throw new ConflictException("You're no longer an admin.");
        }

        if (actingDeviceId is { } device && !await db.Devices.AnyAsync(d => d.Id == device && d.RevokedAt == null, cancellationToken))
        {
            throw new ConflictException("The device you're using was revoked.");
        }
    }

    private async Task<Member> MemberByIdAsync(Guid memberId, CancellationToken cancellationToken) =>
        await db.Members.AsNoTracking().SingleOrDefaultAsync(m => m.Id == memberId, cancellationToken)
            ?? throw new NotFoundException("No such member.");

    private async Task<Member> MemberByNameAsync(string? name, CancellationToken cancellationToken)
    {
        var displayName = Names.Valid(name, field: NameField, what: "member name");
        return await db.Members.AsNoTracking().SingleOrDefaultAsync(m => m.DisplayName == displayName, cancellationToken)
            ?? throw new NotFoundException($"No member is named '{displayName}'.");
    }

    private static void RefuseIfDeactivated(Member member)
    {
        if (member.DeactivatedAt is not null)
        {
            throw new ConflictException($"'{member.DisplayName}' is deactivated.");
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

    /// <summary>Issues a new pairing code for an existing, active member (e.g. a second device), from the server tool.</summary>
    public async Task<IssuedPairingCode> IssueCodeForAsync(string? name, CancellationToken cancellationToken)
    {
        var member = await MemberByNameAsync(name, cancellationToken);
        RefuseIfDeactivated(member);
        return await pairing.IssueAsync(member.Id, createdBy: null, cancellationToken);
    }

    /// <summary>A save failed because another member already has this name (e.g. two add-member runs at once).</summary>
    internal static bool IsDuplicateName(DbUpdateException error) =>
        error.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "ix_members_display_name" };

    private async Task<IssuedPairingCode> CreateMemberAsync(string? name, MemberRole role, Func<Task>? checkFirst, Guid? createdBy, Guid? createdByDeviceId, CancellationToken cancellationToken)
    {
        var displayName = Names.Valid(name, field: NameField, what: "member name");

        // Member and code are created together, or not at all.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (checkFirst is not null)
        {
            await checkFirst();
        }

        if (await db.Members.AnyAsync(m => m.DisplayName == displayName, cancellationToken))
        {
            throw new ConflictException($"A member named '{displayName}' already exists.", NameField);
        }

        var used = await db.Members.Where(m => m.DeactivatedAt == null).Select(m => m.Color).ToListAsync(cancellationToken);
        var member = new Member { DisplayName = displayName, Role = role, Color = MemberColors.FirstFree(used), CreatedAt = time.GetUtcNow() };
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
            throw new ConflictException($"A member named '{displayName}' already exists.", NameField);
        }
        catch
        {
            // The transaction rolls back; don't leave a member tracked that was never saved.
            db.Entry(member).State = EntityState.Detached;
            throw;
        }
    }
}
