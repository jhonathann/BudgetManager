using BudgetManager.Domain.Members;
using BudgetManager.Domain.Refusals;
using BudgetManager.Infrastructure.Auth;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Npgsql;

namespace BudgetManager.Infrastructure.Tests.Auth;

/// <summary>Each test gets its own empty database, because "is there an admin yet?" is a database-wide question.</summary>
public class MemberAdministrationTests(PostgresFixture postgres)
{
    private static readonly DateTimeOffset Now = new(2026, 3, 1, 12, 0, 0, TimeSpan.Zero);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly FakeTimeProvider _time = new(Now);

    [Fact]
    public async Task Bootstrap_creates_the_first_admin_with_a_code()
    {
        await using var db = await FreshDatabaseAsync();

        var issued = await Administration(db).BootstrapAdminAsync("  Ana  ", Ct);

        var admin = await db.Members.SingleAsync(Ct);
        Assert.Equal("Ana", admin.DisplayName);
        Assert.Equal(MemberRole.Admin, admin.Role);
        Assert.Equal(Now, admin.CreatedAt);
        Assert.NotNull(await new PairingService(db, TestSettings.Hasher, _time).RedeemAsync(issued.Code, "Phone", DevicePlatform.Android, Ct));
    }

    [Fact]
    public async Task Bootstrap_is_refused_once_an_admin_exists()
    {
        await using var db = await FreshDatabaseAsync();
        await Administration(db).BootstrapAdminAsync("Ana", Ct);

        var refusal = await Assert.ThrowsAsync<ConflictException>(() => Administration(db).BootstrapAdminAsync("Luis", Ct));

        Assert.Contains("already exists", refusal.Message, StringComparison.Ordinal);
        Assert.Equal(1, await db.Members.CountAsync(Ct));
    }

    [Fact]
    public async Task Adding_a_member_creates_a_regular_member_with_a_code()
    {
        await using var db = await FreshDatabaseAsync();

        var issued = await Administration(db).AddMemberAsync("Luis", Ct);

        Assert.Equal(MemberRole.Member, (await db.Members.SingleAsync(Ct)).Role);
        Assert.Equal(Now + PairingCodes.Lifetime, issued.ExpiresAt);
    }

    [Fact]
    public async Task Member_names_must_be_unique()
    {
        await using var db = await FreshDatabaseAsync();
        await Administration(db).AddMemberAsync("Luis", Ct);

        var refusal = await Assert.ThrowsAsync<ConflictException>(() => Administration(db).AddMemberAsync(" Luis ", Ct));

        Assert.Contains("already exists", refusal.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public async Task A_member_name_is_required(string? name)
    {
        await using var db = await FreshDatabaseAsync();

        await Assert.ThrowsAsync<InvalidValueException>(() => Administration(db).AddMemberAsync(name, Ct));
    }

    [Fact]
    public async Task Member_names_are_limited_to_100_characters()
    {
        await using var db = await FreshDatabaseAsync();
        await Administration(db).AddMemberAsync(new string('a', 100), Ct);

        await Assert.ThrowsAsync<InvalidValueException>(() => Administration(db).AddMemberAsync(new string('b', 101), Ct));
    }

    [Fact]
    public async Task An_existing_member_can_get_another_code()
    {
        await using var db = await FreshDatabaseAsync();
        await Administration(db).AddMemberAsync("Luis", Ct);

        await Administration(db).IssueCodeForAsync("Luis", Ct);

        Assert.Equal(2, await db.PairingCodes.CountAsync(Ct));
    }

    [Fact]
    public async Task A_code_for_an_unknown_member_is_refused()
    {
        await using var db = await FreshDatabaseAsync();

        var refusal = await Assert.ThrowsAsync<NotFoundException>(() => Administration(db).IssueCodeForAsync("Nobody", Ct));

        Assert.Contains("No member", refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_code_for_a_deactivated_member_is_refused()
    {
        await using var db = await FreshDatabaseAsync();
        await Administration(db).AddMemberAsync("Luis", Ct);
        var member = await db.Members.SingleAsync(Ct);
        member.DeactivatedAt = Now;
        await db.SaveChangesAsync(Ct);

        var refusal = await Assert.ThrowsAsync<ConflictException>(() => Administration(db).IssueCodeForAsync("Luis", Ct));

        Assert.Contains("deactivated", refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task If_the_code_cannot_be_issued_the_member_is_not_created_either()
    {
        await using var db = await FreshDatabaseAsync();
        await Administration(db).AddMemberAsync("Ana", Ct);
        var taken = PairingCodes.Generate();
        await new PairingService(db, TestSettings.Hasher, _time, () => taken).IssueAsync((await db.Members.SingleAsync(Ct)).Id, null, Ct);
        var alwaysColliding = new PairingService(db, TestSettings.Hasher, _time, () => taken);

        await Assert.ThrowsAsync<DbUpdateException>(() => new MemberAdministration(db, alwaysColliding, _time).AddMemberAsync("Luis", Ct));

        Assert.DoesNotContain(db.ChangeTracker.Entries<Member>(), e => e.Entity.DisplayName == "Luis");
        Assert.False(await db.Members.AnyAsync(m => m.DisplayName == "Luis", Ct));
    }

    [Fact]
    public async Task A_code_collision_while_adding_a_member_is_retried_inside_the_transaction()
    {
        await using var db = await FreshDatabaseAsync();
        await Administration(db).AddMemberAsync("Ana", Ct);
        var taken = PairingCodes.Generate();
        await new PairingService(db, TestSettings.Hasher, _time, () => taken).IssueAsync((await db.Members.SingleAsync(Ct)).Id, null, Ct);
        var fresh = PairingCodes.Generate();
        var draws = new Queue<string>([taken, fresh]);

        var issued = await new MemberAdministration(db, new PairingService(db, TestSettings.Hasher, _time, draws.Dequeue), _time).AddMemberAsync("Luis", Ct);

        Assert.Equal(PairingCodes.Format(fresh), issued.Code);
        await using var check = new BudgetDbContext(BudgetDatabase.CreateOptions(db.Database.GetConnectionString()!));
        Assert.True(await check.Members.AnyAsync(m => m.DisplayName == "Luis", Ct));
    }

    [Fact]
    public async Task A_bootstrap_waiting_on_another_sees_its_admin_and_is_refused()
    {
        var database = await postgres.CreateDatabaseAsync();

        // Another bootstrap holds the lock and has created its admin, not yet committed.
        await using var other = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        await using var otherTransaction = await other.Database.BeginTransactionAsync(Ct);
        await other.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({0x4275_6467_6574_4D67L})", Ct);
        other.Members.Add(new Member { DisplayName = "Ana", Role = MemberRole.Admin });
        await other.SaveChangesAsync(Ct);

        await using var db = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var bootstrap = Administration(db).BootstrapAdminAsync("Luis", Ct);
        await PostgresFixture.WaitUntilBlockedAsync(database, "pg_advisory_xact_lock", Ct);
        await otherTransaction.CommitAsync(Ct);

        await Assert.ThrowsAsync<ConflictException>(() => bootstrap);
        Assert.Equal(1, await db.Members.CountAsync(m => m.Role == MemberRole.Admin, Ct));
    }

    [Fact]
    public async Task A_name_taken_by_a_concurrent_add_is_refused_cleanly()
    {
        var database = await postgres.CreateDatabaseAsync();

        // Another add-member has inserted "Luis" but not committed: our check can't see it yet.
        await using var other = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        await using var otherTransaction = await other.Database.BeginTransactionAsync(Ct);
        other.Members.Add(new Member { DisplayName = "Luis" });
        await other.SaveChangesAsync(Ct);

        await using var db = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var add = Administration(db).AddMemberAsync("Luis", Ct);
        await PostgresFixture.WaitUntilBlockedAsync(database, "INSERT INTO members", Ct);
        await otherTransaction.CommitAsync(Ct);

        var refusal = await Assert.ThrowsAsync<ConflictException>(() => add);
        Assert.Contains("already exists", refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(db.ChangeTracker.Entries<Member>(), e => e.State == EntityState.Added);
    }

    [Fact]
    public void Only_a_duplicate_display_name_counts_as_a_name_clash()
    {
        Assert.True(MemberAdministration.IsDuplicateName(Failure(new PostgresException("x", "ERROR", "ERROR", PostgresErrorCodes.UniqueViolation, constraintName: "ix_members_display_name"))));
        Assert.False(MemberAdministration.IsDuplicateName(Failure(new PostgresException("x", "ERROR", "ERROR", PostgresErrorCodes.UniqueViolation, constraintName: "pk_members"))));
        Assert.False(MemberAdministration.IsDuplicateName(Failure(new PostgresException("x", "ERROR", "ERROR", PostgresErrorCodes.CheckViolation, constraintName: "ix_members_display_name"))));
        Assert.False(MemberAdministration.IsDuplicateName(Failure(new InvalidOperationException("not from PostgreSQL"))));

        static DbUpdateException Failure(Exception inner) => new("save failed", inner);
    }

    // ---- Managing members and devices from the app

    [Fact]
    public async Task An_admin_issued_code_records_the_admin()
    {
        await using var db = await FreshDatabaseAsync();
        await Administration(db).BootstrapAdminAsync("Ana", Ct);
        var admin = await db.Members.SingleAsync(Ct);

        var added = await Administration(db).AddMemberAsync("Luis", admin.Id, null, Ct);
        var another = await Administration(db).IssueCodeForMemberAsync(added.MemberId, admin.Id, null, Ct);

        Assert.Equal(added.MemberId, another.MemberId);
        Assert.Equal(2, await db.PairingCodes.CountAsync(p => p.MemberId == added.MemberId && p.CreatedBy == admin.Id, Ct));
    }

    [Fact]
    public async Task A_code_for_an_unknown_or_deactivated_member_id_is_refused()
    {
        await using var db = await FreshDatabaseAsync();
        var admin = await BootstrapAsync(db);
        var luis = await Administration(db).AddMemberAsync("Luis", Ct);
        await db.Members.Where(m => m.Id == luis.MemberId).ExecuteUpdateAsync(s => s.SetProperty(m => m.DeactivatedAt, Now), Ct);

        await Assert.ThrowsAsync<NotFoundException>(() => Administration(db).IssueCodeForMemberAsync(Guid.CreateVersion7(), admin, null, Ct));
        var refusal = await Assert.ThrowsAsync<ConflictException>(() => Administration(db).IssueCodeForMemberAsync(luis.MemberId, admin, null, Ct));
        Assert.Contains("deactivated", refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Members_are_listed_by_name_with_their_devices()
    {
        await using var db = await FreshDatabaseAsync();
        var luis = await Administration(db).AddMemberAsync("Luis", Ct);
        await Administration(db).AddMemberAsync("Ana", Ct);
        var phone = await PairAsync(db, luis.Code, "Phone");
        _time.Advance(TimeSpan.FromMinutes(1));
        await PairAsync(db, (await Administration(db).IssueCodeForAsync("Luis", Ct)).Code, "Laptop");

        var members = await Administration(db).ListMembersAsync(Ct);

        Assert.Equal(["Ana", "Luis"], members.Select(m => m.DisplayName));
        Assert.Empty(members[0].Devices);
        Assert.Equal(["Phone", "Laptop"], members[1].Devices.Select(d => d.Name));
        var first = members[1].Devices[0];
        Assert.Equal((phone, DevicePlatform.Android, Now), (first.Id, first.Platform, first.CreatedAt));
        Assert.Equal(["Phone", "Laptop"], (await Administration(db).ListDevicesAsync(luis.MemberId, Ct)).Select(d => d.Name));
    }

    [Fact]
    public async Task Revoking_a_device_records_when_and_that_a_person_did_it()
    {
        await using var db = await FreshDatabaseAsync();
        var admin = await BootstrapAsync(db);
        var luis = await Administration(db).AddMemberAsync("Luis", Ct);
        var phone = await PairAsync(db, luis.Code, "Phone");

        await Administration(db).RevokeDeviceAsync(phone, admin, null, Ct);

        var device = await db.Devices.AsNoTracking().SingleAsync(d => d.Id == phone, Ct);
        Assert.Equal((Now, RevocationReason.Admin), (device.RevokedAt, device.RevokedReason));
    }

    [Fact]
    public async Task Revoking_an_already_revoked_device_keeps_its_original_reason()
    {
        await using var db = await FreshDatabaseAsync();
        var admin = await BootstrapAsync(db);
        var luis = await Administration(db).AddMemberAsync("Luis", Ct);
        var phone = await PairAsync(db, luis.Code, "Phone");
        var earlier = Now.AddDays(-1);
        await db.Devices.Where(d => d.Id == phone).ExecuteUpdateAsync(s => s.SetProperty(d => d.RevokedAt, earlier).SetProperty(d => d.RevokedReason, RevocationReason.TokenReuse), Ct);

        await Administration(db).RevokeDeviceAsync(phone, admin, null, Ct);

        var device = await db.Devices.AsNoTracking().SingleAsync(d => d.Id == phone, Ct);
        Assert.Equal((earlier, RevocationReason.TokenReuse), (device.RevokedAt, device.RevokedReason));
    }

    [Fact]
    public async Task Revoking_an_unknown_device_is_refused()
    {
        await using var db = await FreshDatabaseAsync();
        var admin = await BootstrapAsync(db);

        await Assert.ThrowsAsync<NotFoundException>(() => Administration(db).RevokeDeviceAsync(Guid.CreateVersion7(), admin, null, Ct));
    }

    [Fact]
    public async Task Deactivating_a_member_revokes_all_their_devices_together()
    {
        await using var db = await FreshDatabaseAsync();
        await Administration(db).BootstrapAdminAsync("Ana", Ct);
        var admin = await db.Members.SingleAsync(Ct);
        var luis = await Administration(db).AddMemberAsync("Luis", Ct);
        var phone = await PairAsync(db, luis.Code, "Phone");
        var laptop = await PairAsync(db, (await Administration(db).IssueCodeForAsync("Luis", Ct)).Code, "Laptop");
        await db.Devices.Where(d => d.Id == laptop).ExecuteUpdateAsync(s => s.SetProperty(d => d.RevokedAt, Now.AddDays(-1)).SetProperty(d => d.RevokedReason, RevocationReason.TokenReuse), Ct);

        await Administration(db).DeactivateMemberAsync(luis.MemberId, admin.Id, null, Ct);
        _time.Advance(TimeSpan.FromMinutes(1));
        await Administration(db).DeactivateMemberAsync(luis.MemberId, admin.Id, null, Ct); // again, later: nothing changes

        Assert.Equal(Now, (await db.Members.AsNoTracking().SingleAsync(m => m.Id == luis.MemberId, Ct)).DeactivatedAt);
        var devices = await db.Devices.AsNoTracking().ToDictionaryAsync(d => d.Id, Ct);
        Assert.Equal((Now, RevocationReason.Admin), (devices[phone].RevokedAt, devices[phone].RevokedReason));
        Assert.Equal(RevocationReason.TokenReuse, devices[laptop].RevokedReason); // its own reason is kept
        Assert.Null((await db.Members.AsNoTracking().SingleAsync(m => m.Id == admin.Id, Ct)).DeactivatedAt);
    }

    [Fact]
    public async Task An_admin_cannot_deactivate_themselves_and_unknown_members_are_refused()
    {
        await using var db = await FreshDatabaseAsync();
        await Administration(db).BootstrapAdminAsync("Ana", Ct);
        var admin = await db.Members.SingleAsync(Ct);

        var refusal = await Assert.ThrowsAsync<ConflictException>(() => Administration(db).DeactivateMemberAsync(admin.Id, admin.Id, null, Ct));
        Assert.Contains("yourself", refusal.Message, StringComparison.Ordinal);
        await Assert.ThrowsAsync<NotFoundException>(() => Administration(db).DeactivateMemberAsync(Guid.CreateVersion7(), admin.Id, null, Ct));
    }

    [Fact]
    public async Task If_revoking_the_devices_fails_the_member_stays_active()
    {
        await using var db = await FreshDatabaseAsync();
        await Administration(db).BootstrapAdminAsync("Ana", Ct);
        var admin = await db.Members.SingleAsync(Ct);
        var luis = await Administration(db).AddMemberAsync("Luis", Ct);
        await PairAsync(db, luis.Code, "Phone");
        var options = new DbContextOptionsBuilder<BudgetDbContext>();
        BudgetDatabase.Configure(options, db.Database.GetConnectionString()!);
        options.AddInterceptors(new FailDeviceRevocation());
        await using var failing = new BudgetDbContext(options.Options);

        await Assert.ThrowsAsync<InvalidOperationException>(() => Administration(failing).DeactivateMemberAsync(luis.MemberId, admin.Id, null, Ct));

        Assert.Null((await db.Members.AsNoTracking().SingleAsync(m => m.Id == luis.MemberId, Ct)).DeactivatedAt);
    }

    [Fact]
    public async Task An_admin_cannot_revoke_the_device_they_are_using()
    {
        await using var db = await FreshDatabaseAsync();
        var admin = await BootstrapAsync(db);
        var luis = await Administration(db).AddMemberAsync("Luis", Ct);
        var phone = await PairAsync(db, luis.Code, "Phone");

        var refusal = await Assert.ThrowsAsync<ConflictException>(() => Administration(db).RevokeDeviceAsync(phone, admin, phone, Ct));

        Assert.Contains("you're using", refusal.Message, StringComparison.Ordinal);
        Assert.Null((await db.Devices.AsNoTracking().SingleAsync(d => d.Id == phone, Ct)).RevokedAt);
    }

    [Fact]
    public async Task Devices_show_which_admin_device_issued_their_code()
    {
        await using var db = await FreshDatabaseAsync();
        var bootstrap = await Administration(db).BootstrapAdminAsync("Ana", Ct);
        var adminPhone = await PairAsync(db, bootstrap.Code, "Admin phone");
        var luis = await Administration(db).AddMemberAsync("Luis", bootstrap.MemberId, adminPhone, Ct);
        var luisPhone = await PairAsync(db, luis.Code, "Phone");
        var older = new Device { MemberId = luis.MemberId, Name = "Paired before the audit links", TokenHash = [7, 7], TokenRotatedAt = _time.GetUtcNow() };
        db.Devices.Add(older);
        await db.SaveChangesAsync(Ct);

        var members = await Administration(db).ListMembersAsync(Ct);

        Assert.Null(members.Single(m => m.Id == bootstrap.MemberId).Devices.Single().PairedByDeviceId); // server tool
        Assert.Equal(adminPhone, members.Single(m => m.Id == luis.MemberId).Devices.Single(d => d.Id == luisPhone).PairedByDeviceId);
        var luisDevices = await Administration(db).ListDevicesAsync(luis.MemberId, Ct);
        Assert.Equal(adminPhone, luisDevices.Single(d => d.Id == luisPhone).PairedByDeviceId);
        Assert.Null(luisDevices.Single(d => d.Id == older.Id).PairedByDeviceId);
        Assert.NotNull((await db.Devices.AsNoTracking().SingleAsync(d => d.Id == luisPhone, Ct)).PairingCodeId);
    }

    [Fact]
    public async Task A_pairing_waiting_on_a_deactivation_stops_and_leaves_the_code_unused()
    {
        var database = await postgres.CreateDatabaseAsync();
        await using var db = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var luis = await Administration(db).AddMemberAsync("Luis", Ct);
        await using var other = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        await using var otherTransaction = await other.Database.BeginTransactionAsync(Ct);
        await other.Database.ExecuteSqlAsync($"UPDATE members SET deactivated_at = now() WHERE id = {luis.MemberId}", Ct);

        await using var pairingDb = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var redeem = new PairingService(pairingDb, TestSettings.Hasher, _time).RedeemAsync(luis.Code, "Phone", DevicePlatform.Android, Ct);
        await PostgresFixture.WaitUntilBlockedAsync(database, "FOR SHARE", Ct);
        await otherTransaction.CommitAsync(Ct);

        Assert.Null(await redeem);
        Assert.False(await db.Devices.AnyAsync(d => d.MemberId == luis.MemberId, Ct));
        Assert.Null((await db.PairingCodes.AsNoTracking().SingleAsync(p => p.MemberId == luis.MemberId, Ct)).UsedAt);
    }

    [Fact]
    public async Task A_deactivation_waiting_on_a_pairing_also_revokes_the_new_device()
    {
        var database = await postgres.CreateDatabaseAsync();
        await using var db = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        await Administration(db).BootstrapAdminAsync("Ana", Ct);
        var admin = await db.Members.SingleAsync(Ct);
        var luis = await Administration(db).AddMemberAsync("Luis", Ct);

        // A pairing in progress: it holds the member (shared lock) and has inserted its device, not yet committed.
        var newDevice = Guid.CreateVersion7();
        await using var other = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        await using var otherTransaction = await other.Database.BeginTransactionAsync(Ct);
        await other.Database.ExecuteSqlAsync($"SELECT 1 FROM members WHERE id = {luis.MemberId} FOR SHARE", Ct);
        await other.Database.ExecuteSqlAsync($"INSERT INTO devices (id, member_id, name, platform, token_hash, token_rotated_at) VALUES ({newDevice}, {luis.MemberId}, 'Phone', 'android', {new byte[] { 8, 8 }}, now())", Ct);

        await using var deactivationDb = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var deactivate = Administration(deactivationDb).DeactivateMemberAsync(luis.MemberId, admin.Id, null, Ct);
        await PostgresFixture.WaitUntilBlockedAsync(database, "FOR NO KEY UPDATE", Ct); // at the admin lock, which takes Luis too
        await otherTransaction.CommitAsync(Ct);
        await deactivate;

        var device = await db.Devices.AsNoTracking().SingleAsync(d => d.Id == newDevice, Ct);
        Assert.Equal(RevocationReason.Admin, device.RevokedReason);
    }

    /// <summary>Makes revoking a member's devices fail, after the member was already marked deactivated.</summary>
    private sealed class FailDeviceRevocation : Microsoft.EntityFrameworkCore.Diagnostics.DbCommandInterceptor
    {
        public override ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>> NonQueryExecutingAsync(
            System.Data.Common.DbCommand command,
            Microsoft.EntityFrameworkCore.Diagnostics.CommandEventData eventData,
            Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result,
            CancellationToken cancellationToken = default) =>
            command.CommandText.Contains("UPDATE devices", StringComparison.Ordinal)
                ? throw new InvalidOperationException("Simulated failure while revoking the devices.")
                : base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
    }

    [Fact]
    public async Task Gets_a_member_by_id()
    {
        await using var db = await FreshDatabaseAsync();
        var luis = await Administration(db).AddMemberAsync("Luis", Ct);

        var member = await Administration(db).GetMemberAsync(luis.MemberId, Ct);

        Assert.Equal((luis.MemberId, "Luis", MemberRole.Member), (member.Id, member.DisplayName, member.Role));
    }

    // ---- Roles

    [Fact]
    public async Task An_admin_makes_a_member_an_admin_and_back()
    {
        await using var db = await FreshDatabaseAsync();
        var admin = await BootstrapAsync(db);
        var luis = await Administration(db).AddMemberAsync("Luis", Ct);

        await Administration(db).SetRoleAsync(luis.MemberId, MemberRole.Admin, admin, null, Ct);
        Assert.Equal(MemberRole.Admin, await RoleAsync(db, luis.MemberId));

        await Administration(db).SetRoleAsync(luis.MemberId, MemberRole.Member, admin, null, Ct);
        Assert.Equal(MemberRole.Member, await RoleAsync(db, luis.MemberId));
    }

    [Fact]
    public async Task An_admin_cannot_change_their_own_role_nor_a_deactivated_or_unknown_member()
    {
        await using var db = await FreshDatabaseAsync();
        var admin = await BootstrapAsync(db);
        var luis = await Administration(db).AddMemberAsync("Luis", Ct);
        await Administration(db).DeactivateMemberAsync(luis.MemberId, admin, null, Ct);

        var self = await Assert.ThrowsAsync<ConflictException>(() => Administration(db).SetRoleAsync(admin, MemberRole.Member, admin, null, Ct));
        var deactivated = await Assert.ThrowsAsync<ConflictException>(() => Administration(db).SetRoleAsync(luis.MemberId, MemberRole.Admin, admin, null, Ct));
        await Assert.ThrowsAsync<NotFoundException>(() => Administration(db).SetRoleAsync(Guid.CreateVersion7(), MemberRole.Admin, admin, null, Ct));

        Assert.Equal("You can't change your own role.", self.Message);
        Assert.Equal("'Luis' is deactivated.", deactivated.Message);
        Assert.Equal(MemberRole.Admin, await RoleAsync(db, admin));
    }

    [Fact]
    public async Task An_admin_who_was_demoted_meanwhile_is_refused()
    {
        await using var db = await FreshDatabaseAsync();
        var ana = await BootstrapAsync(db);
        var bea = (await Administration(db).AddMemberAsync("Bea", Ct)).MemberId;
        var luis = (await Administration(db).AddMemberAsync("Luis", Ct)).MemberId;
        await Administration(db).SetRoleAsync(bea, MemberRole.Admin, ana, null, Ct);
        await Administration(db).SetRoleAsync(bea, MemberRole.Member, ana, null, Ct);

        var role = await Assert.ThrowsAsync<ConflictException>(() => Administration(db).SetRoleAsync(ana, MemberRole.Member, bea, null, Ct));
        var deactivate = await Assert.ThrowsAsync<ConflictException>(() => Administration(db).DeactivateMemberAsync(luis, bea, null, Ct));

        Assert.Equal("You're no longer an admin.", role.Message);
        Assert.Equal("You're no longer an admin.", deactivate.Message);
    }

    [Fact]
    public async Task Every_admin_action_from_the_app_refuses_an_admin_who_was_demoted_meanwhile()
    {
        await using var db = await FreshDatabaseAsync();
        var ana = await BootstrapAsync(db);
        var bea = (await Administration(db).AddMemberAsync("Bea", Ct)).MemberId;
        var luis = await Administration(db).AddMemberAsync("Luis", Ct);
        var phone = await PairAsync(db, luis.Code, "Phone");
        await Administration(db).SetRoleAsync(bea, MemberRole.Admin, ana, null, Ct);
        await Administration(db).SetRoleAsync(bea, MemberRole.Member, ana, null, Ct);

        Func<Task>[] actions =
        [
            () => Administration(db).AddMemberAsync("Marta", bea, null, Ct),
            () => Administration(db).IssueCodeForMemberAsync(luis.MemberId, bea, null, Ct),
            () => Administration(db).RevokeDeviceAsync(phone, bea, null, Ct),
            () => Administration(db).SetMemberColorAsync(luis.MemberId, "#FF7FA8", bea, null, Ct),
        ];
        foreach (var action in actions)
        {
            Assert.Equal("You're no longer an admin.", (await Assert.ThrowsAsync<ConflictException>(action)).Message);
        }

        Assert.False(await db.Members.AnyAsync(m => m.DisplayName == "Marta", Ct));
        Assert.Null((await db.Devices.AsNoTracking().SingleAsync(d => d.Id == phone, Ct)).RevokedAt);
        Assert.Equal(MemberColors.Palette[2], (await db.Members.AsNoTracking().SingleAsync(m => m.Id == luis.MemberId, Ct)).Color); // kept
    }

    [Fact]
    public async Task An_admin_whose_device_was_revoked_meanwhile_is_refused()
    {
        // Ana revokes Bea's only device while Bea demotes Ana: whichever goes second is refused, so the family
        // never ends up with an admin who has no device.
        await using var db = await FreshDatabaseAsync();
        var ana = await BootstrapAsync(db);
        var bea = await Administration(db).AddMemberAsync("Bea", Ct);
        var beasPhone = await PairAsync(db, bea.Code, "Phone");
        await Administration(db).SetRoleAsync(bea.MemberId, MemberRole.Admin, ana, null, Ct);
        await Administration(db).RevokeDeviceAsync(beasPhone, ana, null, Ct);

        var refusal = await Assert.ThrowsAsync<ConflictException>(
            () => Administration(db).SetRoleAsync(ana, MemberRole.Member, bea.MemberId, beasPhone, Ct));

        Assert.Equal("The device you're using was revoked.", refusal.Message);
        Assert.Equal(MemberRole.Admin, await RoleAsync(db, ana));
    }

    [Fact]
    public async Task Setting_the_role_a_member_already_has_changes_nothing()
    {
        await using var db = await FreshDatabaseAsync();
        var ana = await BootstrapAsync(db);
        var luis = (await Administration(db).AddMemberAsync("Luis", Ct)).MemberId;

        Assert.False(await Administration(db).SetRoleAsync(luis, MemberRole.Member, ana, null, Ct));
        Assert.True(await Administration(db).SetRoleAsync(luis, MemberRole.Admin, ana, null, Ct));
        Assert.False(await Administration(db).SetRoleAsync("Luis", MemberRole.Admin, Ct));
        Assert.False(await Administration(db).SetRoleAsync("Ana", MemberRole.Admin, Ct)); // the only admin before Luis, kept
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Two_admins_acting_on_each_other_at_once_leave_one_admin(bool deactivating)
    {
        // Ana demotes (or deactivates) Bea while Bea does the same to Ana: the second waits for the first's lock
        // on the admins, then sees she's no longer an admin and is refused.
        var database = await postgres.CreateDatabaseAsync();
        await using var db = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var ana = await BootstrapAsync(db);
        var bea = (await Administration(db).AddMemberAsync("Bea", Ct)).MemberId;
        await Administration(db).SetRoleAsync(bea, MemberRole.Admin, ana, null, Ct);
        await using var anas = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        await using var anasTransaction = await anas.Database.BeginTransactionAsync(Ct);
        await anas.Database.ExecuteSqlAsync(MemberAdministration.LockAdminsSql(target: bea), Ct);
        if (deactivating)
        {
            await anas.Database.ExecuteSqlAsync($"UPDATE members SET deactivated_at = now() WHERE id = {bea}", Ct);
        }
        else
        {
            await anas.Database.ExecuteSqlAsync($"UPDATE members SET role = 'member' WHERE id = {bea}", Ct);
        }

        await using var beas = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var beasAction = deactivating
            ? Administration(beas).DeactivateMemberAsync(ana, bea, null, Ct)
            : Administration(beas).SetRoleAsync(ana, MemberRole.Member, bea, null, Ct);
        await PostgresFixture.WaitUntilBlockedAsync(database, "FOR NO KEY UPDATE", Ct);
        await anasTransaction.CommitAsync(Ct);

        var refusal = await Assert.ThrowsAsync<ConflictException>(() => beasAction);
        Assert.Equal("You're no longer an admin.", refusal.Message);
        var anaNow = await db.Members.AsNoTracking().SingleAsync(m => m.Id == ana, Ct);
        Assert.Equal((MemberRole.Admin, (DateTimeOffset?)null), (anaNow.Role, anaNow.DeactivatedAt));
    }

    [Fact]
    public async Task The_server_tool_changes_roles_by_name_but_never_removes_the_last_admin()
    {
        await using var db = await FreshDatabaseAsync();
        await BootstrapAsync(db);
        var luis = (await Administration(db).AddMemberAsync("Luis", Ct)).MemberId;

        var last = await Assert.ThrowsAsync<ConflictException>(() => Administration(db).SetRoleAsync("Ana", MemberRole.Member, Ct));
        await Administration(db).SetRoleAsync(" Luis ", MemberRole.Admin, Ct);
        await Administration(db).SetRoleAsync("Ana", MemberRole.Member, Ct); // Luis is an admin now
        await Administration(db).SetRoleAsync("Ana", MemberRole.Admin, Ct);
        var unknown = await Assert.ThrowsAsync<NotFoundException>(() => Administration(db).SetRoleAsync("Nadie", MemberRole.Admin, Ct));

        Assert.Equal("'Ana' is the only admin: make someone else an admin first.", last.Message);
        Assert.Equal("No member is named 'Nadie'.", unknown.Message);
        Assert.Equal(MemberRole.Admin, await RoleAsync(db, luis));
    }

    [Fact]
    public async Task The_server_tool_cannot_change_a_deactivated_members_role()
    {
        await using var db = await FreshDatabaseAsync();
        var admin = await BootstrapAsync(db);
        var luis = (await Administration(db).AddMemberAsync("Luis", Ct)).MemberId;
        await Administration(db).DeactivateMemberAsync(luis, admin, null, Ct);

        var refusal = await Assert.ThrowsAsync<ConflictException>(() => Administration(db).SetRoleAsync("Luis", MemberRole.Admin, Ct));

        Assert.Equal("'Luis' is deactivated.", refusal.Message);
    }

    [Fact]
    public async Task The_family_is_listed_by_name_with_who_is_active()
    {
        await using var db = await FreshDatabaseAsync();
        var ana = await BootstrapAsync(db);
        var luis = (await Administration(db).AddMemberAsync("Luis", Ct)).MemberId;
        var bea = (await Administration(db).AddMemberAsync("Bea", Ct)).MemberId;
        await Administration(db).DeactivateMemberAsync(luis, ana, null, Ct);

        var family = await Administration(db).ListFamilyAsync(Ct);

        Assert.Equal([("Ana", true, "#5BD46A"), ("Bea", true, "#7FB2FF"), ("Luis", false, "#B69CFF")], family.Select(m => (m.DisplayName, m.Active, m.Color)));
        Assert.Equal([ana, bea, luis], family.Select(m => m.Id));
    }

    [Fact]
    public async Task A_new_member_takes_the_first_colour_no_active_member_has()
    {
        await using var db = await FreshDatabaseAsync();
        var ana = await BootstrapAsync(db); // the first colour
        var luis = (await Administration(db).AddMemberAsync("Luis", Ct)).MemberId; // the second
        await Administration(db).AddMemberAsync("Bea", Ct); // the third
        await Administration(db).DeactivateMemberAsync(luis, ana, null, Ct); // the second is free again

        var carla = (await Administration(db).AddMemberAsync("Carla", Ct)).MemberId;

        Assert.Equal(MemberColors.Palette[1], (await db.Members.SingleAsync(m => m.Id == carla, Ct)).Color);
    }

    [Fact]
    public async Task A_member_sets_their_own_colour_and_only_theirs()
    {
        await using var db = await FreshDatabaseAsync();
        var ana = await BootstrapAsync(db);
        var luis = (await Administration(db).AddMemberAsync("Luis", Ct)).MemberId;

        await Administration(db).SetOwnColorAsync(luis, "#ff7fa8", Ct);

        Assert.Equal([("Ana", "#5BD46A"), ("Luis", "#FF7FA8")], // stored in upper case; Ana keeps hers
            (await db.Members.AsNoTracking().OrderBy(m => m.DisplayName).ToListAsync(Ct)).Select(m => (m.DisplayName, m.Color)));
        var refusal = await Assert.ThrowsAsync<InvalidValueException>(() => Administration(db).SetOwnColorAsync(ana, MemberColors.Household, Ct));
        Assert.Equal("color", refusal.Field);
        Assert.Equal("#5BD46A", (await db.Members.AsNoTracking().SingleAsync(m => m.Id == ana, Ct)).Color);
    }

    [Fact]
    public async Task An_admin_sets_an_active_members_colour_which_familia_s_list_carries()
    {
        await using var db = await FreshDatabaseAsync();
        var ana = await BootstrapAsync(db);
        var luis = (await Administration(db).AddMemberAsync("Luis", Ct)).MemberId;

        await Administration(db).SetMemberColorAsync(luis, "#ff7fa8", ana, null, Ct);

        Assert.Equal([("Ana", "#5BD46A"), ("Luis", "#FF7FA8")], // stored in upper case; Ana keeps hers
            (await Administration(db).ListMembersAsync(Ct)).Select(m => (m.DisplayName, m.Color)));
    }

    [Fact]
    public async Task An_admin_cannot_set_a_colour_off_the_palette_nor_an_unknown_or_deactivated_members()
    {
        await using var db = await FreshDatabaseAsync();
        var ana = await BootstrapAsync(db);
        var luis = (await Administration(db).AddMemberAsync("Luis", Ct)).MemberId;
        var bea = (await Administration(db).AddMemberAsync("Bea", Ct)).MemberId;
        await Administration(db).DeactivateMemberAsync(bea, ana, null, Ct);

        var offPalette = await Assert.ThrowsAsync<InvalidValueException>(() => Administration(db).SetMemberColorAsync(luis, MemberColors.Household, ana, null, Ct));
        await Assert.ThrowsAsync<NotFoundException>(() => Administration(db).SetMemberColorAsync(Guid.CreateVersion7(), "#FF7FA8", ana, null, Ct));
        var deactivated = await Assert.ThrowsAsync<ConflictException>(() => Administration(db).SetMemberColorAsync(bea, "#FF7FA8", ana, null, Ct));

        Assert.Equal("color", offPalette.Field);
        Assert.Contains("deactivated", deactivated.Message, StringComparison.Ordinal);
        Assert.Equal([("Bea", MemberColors.Palette[2]), ("Luis", MemberColors.Palette[1])],
            (await db.Members.AsNoTracking().Where(m => m.Id != ana).OrderBy(m => m.DisplayName).ToListAsync(Ct)).Select(m => (m.DisplayName, m.Color)));
    }

    private async Task<Guid> BootstrapAsync(BudgetDbContext db)
    {
        await Administration(db).BootstrapAdminAsync("Ana", Ct);
        return (await db.Members.SingleAsync(m => m.DisplayName == "Ana", Ct)).Id;
    }

    private static async Task<MemberRole> RoleAsync(BudgetDbContext db, Guid memberId) =>
        (await db.Members.AsNoTracking().SingleAsync(m => m.Id == memberId, Ct)).Role;

    private async Task<Guid> PairAsync(BudgetDbContext db, string code, string deviceName) =>
        (await new PairingService(db, TestSettings.Hasher, _time).RedeemAsync(code, deviceName, DevicePlatform.Android, Ct))!.DeviceId;

    private MemberAdministration Administration(BudgetDbContext db) =>
        new(db, new PairingService(db, TestSettings.Hasher, _time), _time);

    private async Task<BudgetDbContext> FreshDatabaseAsync() =>
        new(BudgetDatabase.CreateOptions(await postgres.CreateDatabaseAsync()));
}
