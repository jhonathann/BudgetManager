using BudgetManager.Domain.Members;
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

        var refusal = await Assert.ThrowsAsync<MemberAdministrationException>(() => Administration(db).BootstrapAdminAsync("Luis", Ct));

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

        var refusal = await Assert.ThrowsAsync<MemberAdministrationException>(() => Administration(db).AddMemberAsync(" Luis ", Ct));

        Assert.Contains("already exists", refusal.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public async Task A_member_name_is_required(string? name)
    {
        await using var db = await FreshDatabaseAsync();

        await Assert.ThrowsAsync<MemberAdministrationException>(() => Administration(db).AddMemberAsync(name!, Ct));
    }

    [Fact]
    public async Task Member_names_are_limited_to_100_characters()
    {
        await using var db = await FreshDatabaseAsync();
        await Administration(db).AddMemberAsync(new string('a', 100), Ct);

        await Assert.ThrowsAsync<MemberAdministrationException>(() => Administration(db).AddMemberAsync(new string('b', 101), Ct));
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

        var refusal = await Assert.ThrowsAsync<MemberAdministrationException>(() => Administration(db).IssueCodeForAsync("Nobody", Ct));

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

        var refusal = await Assert.ThrowsAsync<MemberAdministrationException>(() => Administration(db).IssueCodeForAsync("Luis", Ct));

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

        await Assert.ThrowsAsync<MemberAdministrationException>(() => bootstrap);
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

        var refusal = await Assert.ThrowsAsync<MemberAdministrationException>(() => add);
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

        var added = await Administration(db).AddMemberAsync("Luis", admin.Id, Ct);
        var another = await Administration(db).IssueCodeForMemberAsync(added.MemberId, admin.Id, Ct);

        Assert.Equal(added.MemberId, another.MemberId);
        Assert.Equal(2, await db.PairingCodes.CountAsync(p => p.MemberId == added.MemberId && p.CreatedBy == admin.Id, Ct));
    }

    [Fact]
    public async Task A_code_for_an_unknown_or_deactivated_member_id_is_refused()
    {
        await using var db = await FreshDatabaseAsync();
        var luis = await Administration(db).AddMemberAsync("Luis", Ct);
        await db.Members.Where(m => m.Id == luis.MemberId).ExecuteUpdateAsync(s => s.SetProperty(m => m.DeactivatedAt, Now), Ct);

        await Assert.ThrowsAsync<MemberNotFoundException>(() => Administration(db).IssueCodeForMemberAsync(Guid.CreateVersion7(), luis.MemberId, Ct));
        var refusal = await Assert.ThrowsAsync<MemberAdministrationException>(() => Administration(db).IssueCodeForMemberAsync(luis.MemberId, luis.MemberId, Ct));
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
        var luis = await Administration(db).AddMemberAsync("Luis", Ct);
        var phone = await PairAsync(db, luis.Code, "Phone");

        await Administration(db).RevokeDeviceAsync(phone, Ct);

        var device = await db.Devices.AsNoTracking().SingleAsync(d => d.Id == phone, Ct);
        Assert.Equal((Now, RevocationReason.Admin), (device.RevokedAt, device.RevokedReason));
    }

    [Fact]
    public async Task Revoking_an_already_revoked_device_keeps_its_original_reason()
    {
        await using var db = await FreshDatabaseAsync();
        var luis = await Administration(db).AddMemberAsync("Luis", Ct);
        var phone = await PairAsync(db, luis.Code, "Phone");
        var earlier = Now.AddDays(-1);
        await db.Devices.Where(d => d.Id == phone).ExecuteUpdateAsync(s => s.SetProperty(d => d.RevokedAt, earlier).SetProperty(d => d.RevokedReason, RevocationReason.TokenReuse), Ct);

        await Administration(db).RevokeDeviceAsync(phone, Ct);

        var device = await db.Devices.AsNoTracking().SingleAsync(d => d.Id == phone, Ct);
        Assert.Equal((earlier, RevocationReason.TokenReuse), (device.RevokedAt, device.RevokedReason));
    }

    [Fact]
    public async Task Revoking_an_unknown_device_is_refused()
    {
        await using var db = await FreshDatabaseAsync();

        await Assert.ThrowsAsync<MemberNotFoundException>(() => Administration(db).RevokeDeviceAsync(Guid.CreateVersion7(), Ct));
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

        await Administration(db).DeactivateMemberAsync(luis.MemberId, admin.Id, Ct);
        await Administration(db).DeactivateMemberAsync(luis.MemberId, admin.Id, Ct); // again: nothing changes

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

        var refusal = await Assert.ThrowsAsync<MemberAdministrationException>(() => Administration(db).DeactivateMemberAsync(admin.Id, admin.Id, Ct));
        Assert.Contains("yourself", refusal.Message, StringComparison.Ordinal);
        await Assert.ThrowsAsync<MemberNotFoundException>(() => Administration(db).DeactivateMemberAsync(Guid.CreateVersion7(), admin.Id, Ct));
    }

    private async Task<Guid> PairAsync(BudgetDbContext db, string code, string deviceName) =>
        (await new PairingService(db, TestSettings.Hasher, _time).RedeemAsync(code, deviceName, DevicePlatform.Android, Ct))!.DeviceId;

    private MemberAdministration Administration(BudgetDbContext db) =>
        new(db, new PairingService(db, TestSettings.Hasher, _time), _time);

    private async Task<BudgetDbContext> FreshDatabaseAsync() =>
        new(BudgetDatabase.CreateOptions(await postgres.CreateDatabaseAsync()));
}
