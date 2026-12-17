using BudgetManager.Domain.Members;
using BudgetManager.Domain.Refusals;
using BudgetManager.Infrastructure.Auth;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Time.Testing;
using Npgsql;

namespace BudgetManager.Infrastructure.Tests.Auth;

/// <summary>
/// Pairing runs its own transactions, so these tests commit to the shared test database and keep
/// themselves apart with unique members.
/// </summary>
public class PairingServiceTests(PostgresFixture postgres)
{
    private static readonly DateTimeOffset Start = new(2026, 3, 1, 12, 0, 0, TimeSpan.Zero);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly FakeTimeProvider _time = new(Start);

    [Fact]
    public async Task An_issued_code_is_stored_only_as_an_hmac()
    {
        await using var db = postgres.CreateContext();
        var member = await AddMemberAsync(db);

        var issued = await Service(db).IssueAsync(member.Id, createdBy: null, Ct);

        Assert.Matches("^[0-9A-Z]{4}-[0-9A-Z]{4}$", issued.Code);
        Assert.Equal(Start + PairingCodes.Lifetime, issued.ExpiresAt);
        var stored = await db.PairingCodes.SingleAsync(p => p.MemberId == member.Id, Ct);
        Assert.Equal(TestSettings.Hasher.Hash(PairingCodes.Normalize(issued.Code)!), stored.CodeHash);
        Assert.Null(stored.UsedAt);
        Assert.Null(stored.CreatedBy);
    }

    [Fact]
    public async Task Redeeming_pairs_a_device_and_uses_up_the_code()
    {
        await using var db = postgres.CreateContext();
        var member = await AddMemberAsync(db);
        var issued = await Service(db).IssueAsync(member.Id, createdBy: null, Ct);
        _time.Advance(TimeSpan.FromMinutes(3));

        var paired = await Service(db).RedeemAsync(issued.Code, "  Phone  ", DevicePlatform.Android, Ct);

        Assert.NotNull(paired);
        Assert.Equal(member.Id, paired.MemberId);
        db.ChangeTracker.Clear();
        var device = await db.Devices.SingleAsync(d => d.Id == paired.DeviceId, Ct);
        Assert.Equal("Phone", device.Name);
        Assert.Equal(DevicePlatform.Android, device.Platform);
        Assert.Equal(DeviceTokens.Hash(paired.DeviceToken), device.TokenHash);
        Assert.Equal((await db.PairingCodes.SingleAsync(p => p.MemberId == member.Id, Ct)).Id, device.PairingCodeId); // audit link
        Assert.Equal(_time.GetUtcNow(), device.TokenRotatedAt);
        Assert.Equal(_time.GetUtcNow(), (await db.PairingCodes.SingleAsync(p => p.MemberId == member.Id, Ct)).UsedAt);
    }

    [Theory]
    [InlineData(true, false)]  // lowercase
    [InlineData(false, true)]  // without the hyphen
    public async Task Codes_are_accepted_the_way_people_type_them(bool lowercase, bool withoutHyphen)
    {
        await using var db = postgres.CreateContext();
        var member = await AddMemberAsync(db);
        var code = (await Service(db).IssueAsync(member.Id, createdBy: null, Ct)).Code;
        code = lowercase ? code.ToLowerInvariant() : code;
        code = withoutHyphen ? code.Replace("-", "", StringComparison.Ordinal) : code;

        Assert.NotNull(await Service(db).RedeemAsync(code, "Phone", DevicePlatform.Web, Ct));
    }

    [Fact]
    public async Task A_code_works_only_once()
    {
        await using var db = postgres.CreateContext();
        var member = await AddMemberAsync(db);
        var issued = await Service(db).IssueAsync(member.Id, createdBy: null, Ct);
        await Service(db).RedeemAsync(issued.Code, "Phone", DevicePlatform.Android, Ct);

        Assert.Null(await Service(db).RedeemAsync(issued.Code, "Laptop", DevicePlatform.Web, Ct));
    }

    [Fact]
    public async Task A_code_still_works_just_before_it_expires()
    {
        await using var db = postgres.CreateContext();
        var member = await AddMemberAsync(db);
        var issued = await Service(db).IssueAsync(member.Id, createdBy: null, Ct);
        _time.Advance(PairingCodes.Lifetime - TimeSpan.FromSeconds(1));

        Assert.NotNull(await Service(db).RedeemAsync(issued.Code, "Phone", DevicePlatform.Android, Ct));
    }

    [Fact]
    public async Task A_code_is_rejected_once_it_expires()
    {
        await using var db = postgres.CreateContext();
        var member = await AddMemberAsync(db);
        var issued = await Service(db).IssueAsync(member.Id, createdBy: null, Ct);
        _time.Advance(PairingCodes.Lifetime);

        Assert.Null(await Service(db).RedeemAsync(issued.Code, "Phone", DevicePlatform.Android, Ct));
    }

    [Fact]
    public async Task A_deactivated_members_code_is_rejected()
    {
        await using var db = postgres.CreateContext();
        var member = await AddMemberAsync(db);
        var issued = await Service(db).IssueAsync(member.Id, createdBy: null, Ct);
        member.DeactivatedAt = Start;
        await db.SaveChangesAsync(Ct);

        Assert.Null(await Service(db).RedeemAsync(issued.Code, "Phone", DevicePlatform.Android, Ct));
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public async Task A_code_works_only_while_the_admin_who_issued_it_is_still_an_active_admin(bool demoted, bool deactivated, bool works)
    {
        await using var db = postgres.CreateContext();
        var issuer = await AddMemberAsync(db, MemberRole.Admin);
        var member = await AddMemberAsync(db);
        var issued = await Service(db).IssueAsync(member.Id, issuer.Id, Ct);
        issuer.Role = demoted ? MemberRole.Member : MemberRole.Admin;
        issuer.DeactivatedAt = deactivated ? Start : null;
        await db.SaveChangesAsync(Ct);

        var paired = await Service(db).RedeemAsync(issued.Code, "Phone", DevicePlatform.Android, Ct);

        Assert.Equal(works, paired is not null);
        Assert.Equal(works, await db.Devices.AnyAsync(d => d.MemberId == member.Id, Ct)); // refused: no device, the code unused
        Assert.Equal(works, (await db.PairingCodes.AsNoTracking().SingleAsync(p => p.MemberId == member.Id, Ct)).UsedAt is not null);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_code_stops_working_once_the_device_that_issued_it_is_revoked(bool revoked)
    {
        await using var db = postgres.CreateContext();
        var issuer = await AddMemberAsync(db, MemberRole.Admin);
        var issuersPhone = (await Service(db).RedeemAsync((await Service(db).IssueAsync(issuer.Id, null, Ct)).Code, "Phone", DevicePlatform.Android, Ct))!.DeviceId;
        var member = await AddMemberAsync(db);
        var issued = await Service(db).IssueAsync(member.Id, issuer.Id, issuersPhone, Ct);
        if (revoked)
        {
            // A stolen phone, revoked by another admin: the codes it made die with it.
            await db.Devices.Where(d => d.Id == issuersPhone)
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.RevokedAt, Start).SetProperty(d => d.RevokedReason, RevocationReason.Admin), Ct);
        }

        var paired = await Service(db).RedeemAsync(issued.Code, "Phone", DevicePlatform.Android, Ct);

        Assert.Equal(!revoked, paired is not null);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_redeem_takes_turns_with_an_admin_action_on_its_member_or_issuer(bool deactivatingTheMember)
    {
        // The member was added before the admin who issued the code, so has the lower id. The admin action locks
        // both in id order, as the redeem does, so the redeem waits for it (and then sees it) instead of the two
        // deadlocking. The change is made only once the redeem is waiting, as a slow admin request would.
        var database = await postgres.CreateDatabaseAsync();
        await using var db = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var member = await AddMemberAsync(db);
        var issuer = await AddMemberAsync(db, MemberRole.Admin);
        var issued = await Service(db).IssueAsync(member.Id, issuer.Id, Ct);
        await using var admins = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        await using var action = await admins.Database.BeginTransactionAsync(Ct);
        await admins.Database.ExecuteSqlAsync(MemberAdministration.LockAdminsSql(deactivatingTheMember ? member.Id : issuer.Id), Ct);

        await using var pairing = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var redeem = Service(pairing).RedeemAsync(issued.Code, "Phone", DevicePlatform.Android, Ct);
        await PostgresFixture.WaitUntilBlockedAsync(database, "FOR SHARE", Ct);
        if (deactivatingTheMember)
        {
            await admins.Database.ExecuteSqlAsync($"UPDATE members SET deactivated_at = now() WHERE id = {member.Id}", Ct);
        }
        else
        {
            await admins.Database.ExecuteSqlAsync($"UPDATE members SET role = 'member' WHERE id = {issuer.Id}", Ct);
        }

        await action.CommitAsync(Ct);

        Assert.Null(await redeem);
        Assert.Null((await db.PairingCodes.AsNoTracking().SingleAsync(p => p.MemberId == member.Id, Ct)).UsedAt);
        Assert.False(await db.Devices.AnyAsync(d => d.MemberId == member.Id, Ct));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("ZZZZ-ZZZZ")] // well-formed, never issued
    [InlineData("K7QM_2XPF")]  // underscore is not a separator
    [InlineData("not-a-code!")]
    public async Task Unknown_or_malformed_codes_are_rejected(string? code)
    {
        await using var db = postgres.CreateContext();

        Assert.Null(await Service(db).RedeemAsync(code, "Phone", DevicePlatform.Android, Ct));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task A_device_name_is_required(string deviceName)
    {
        await using var db = postgres.CreateContext();

        await Assert.ThrowsAsync<InvalidValueException>(() => Service(db).RedeemAsync("K7QM-2XPF", deviceName, DevicePlatform.Android, Ct));
    }

    [Fact]
    public async Task A_redeem_that_meets_a_concurrent_claim_waits_and_then_gets_nothing()
    {
        var (memberId, code) = await IssueCommittedCodeAsync();

        // Another redeem has claimed the code but not committed yet: it holds the row lock.
        await using var other = postgres.CreateContext();
        await using var otherTransaction = await other.Database.BeginTransactionAsync(Ct);
        await other.Database.ExecuteSqlAsync($"UPDATE pairing_codes SET used_at = now() WHERE member_id = {memberId}", Ct);

        await using var db = postgres.CreateContext();
        var redeem = Service(db).RedeemAsync(code, "Laptop", DevicePlatform.Web, Ct);
        await PostgresFixture.WaitUntilBlockedAsync(postgres.ConnectionString, "UPDATE pairing_codes SET used_at", Ct);
        await otherTransaction.CommitAsync(Ct);

        Assert.Null(await redeem);
        Assert.Equal(0, await db.Devices.CountAsync(d => d.MemberId == memberId, Ct));
    }

    [Fact]
    public async Task A_redeem_that_meets_a_concurrent_claim_that_fails_gets_the_code()
    {
        var (memberId, code) = await IssueCommittedCodeAsync();

        await using var other = postgres.CreateContext();
        await using var otherTransaction = await other.Database.BeginTransactionAsync(Ct);
        await other.Database.ExecuteSqlAsync($"UPDATE pairing_codes SET used_at = now() WHERE member_id = {memberId}", Ct);

        await using var db = postgres.CreateContext();
        var redeem = Service(db).RedeemAsync(code, "Laptop", DevicePlatform.Web, Ct);
        await PostgresFixture.WaitUntilBlockedAsync(postgres.ConnectionString, "UPDATE pairing_codes SET used_at", Ct);
        await otherTransaction.RollbackAsync(Ct);

        Assert.NotNull(await redeem);
    }

    [Fact]
    public async Task If_saving_the_device_fails_the_code_is_not_used_up()
    {
        var (_, code) = await IssueCommittedCodeAsync();
        var options = new DbContextOptionsBuilder<BudgetDbContext>();
        BudgetDatabase.Configure(options, postgres.ConnectionString);
        options.AddInterceptors(new FailDeviceInserts());
        await using var failing = new BudgetDbContext(options.Options);

        await Assert.ThrowsAsync<InvalidOperationException>(() => Service(failing).RedeemAsync(code, "Phone", DevicePlatform.Android, Ct));

        await using var db = postgres.CreateContext();
        Assert.NotNull(await Service(db).RedeemAsync(code, "Phone", DevicePlatform.Android, Ct));
    }

    [Fact]
    public async Task A_new_code_is_drawn_if_it_collides_with_an_unused_one()
    {
        await using var db = postgres.CreateContext();
        var member = await AddMemberAsync(db);
        var taken = UniqueCode();
        await Service(db, () => taken).IssueAsync(member.Id, createdBy: null, Ct);
        var fresh = UniqueCode();
        var draws = new Queue<string>([taken, fresh]);

        var issued = await Service(db, draws.Dequeue).IssueAsync(member.Id, createdBy: null, Ct);

        Assert.Equal(PairingCodes.Format(fresh), issued.Code);
    }

    [Fact]
    public async Task Issuing_gives_up_after_three_collisions()
    {
        await using var db = postgres.CreateContext();
        var member = await AddMemberAsync(db);
        var taken = UniqueCode();
        await Service(db, () => taken).IssueAsync(member.Id, createdBy: null, Ct);
        var draws = 0;

        await Assert.ThrowsAsync<DbUpdateException>(() => Service(db, () => { draws++; return taken; }).IssueAsync(member.Id, createdBy: null, Ct));

        Assert.Equal(3, draws);
        Assert.DoesNotContain(db.ChangeTracker.Entries<PairingCode>(), e => e.State == EntityState.Added);
    }

    [Fact]
    public async Task Other_database_errors_are_not_retried()
    {
        await using var db = postgres.CreateContext();
        var draws = 0;

        // No such member: a foreign key violation, which a new code can't fix.
        await Assert.ThrowsAsync<DbUpdateException>(() => Service(db, () => { draws++; return UniqueCode(); }).IssueAsync(Guid.CreateVersion7(), createdBy: null, Ct));

        Assert.Equal(1, draws);
        Assert.DoesNotContain(db.ChangeTracker.Entries<PairingCode>(), e => e.State == EntityState.Added);
    }

    [Fact]
    public void Only_a_duplicate_unused_code_counts_as_a_collision()
    {
        Assert.True(PairingService.IsCodeCollision(Failure(new PostgresException("x", "ERROR", "ERROR", PostgresErrorCodes.UniqueViolation, constraintName: "ix_pairing_codes_code_hash"))));
        Assert.False(PairingService.IsCodeCollision(Failure(new PostgresException("x", "ERROR", "ERROR", PostgresErrorCodes.UniqueViolation, constraintName: "pk_pairing_codes"))));
        Assert.False(PairingService.IsCodeCollision(Failure(new PostgresException("x", "ERROR", "ERROR", PostgresErrorCodes.ForeignKeyViolation, constraintName: "ix_pairing_codes_code_hash"))));
        Assert.False(PairingService.IsCodeCollision(Failure(new InvalidOperationException("not from PostgreSQL"))));
        Assert.False(PairingService.IsCodeCollision(new DbUpdateException("no inner exception")));

        static DbUpdateException Failure(Exception inner) => new("save failed", inner);
    }

    [Fact]
    public async Task Used_codes_may_repeat_a_value()
    {
        await using var db = postgres.CreateContext();
        var member = await AddMemberAsync(db);
        var code = UniqueCode();
        foreach (var device in new[] { "Phone", "Laptop" })
        {
            var issued = await Service(db, () => code).IssueAsync(member.Id, createdBy: null, Ct);
            Assert.NotNull(await Service(db).RedeemAsync(issued.Code, device, DevicePlatform.Web, Ct));
        }

        Assert.Equal(2, await db.PairingCodes.CountAsync(p => p.MemberId == member.Id && p.UsedAt != null, Ct));
    }

    private PairingService Service(BudgetDbContext db) => new(db, TestSettings.Hasher, _time);

    private PairingService Service(BudgetDbContext db, Func<string> generate) => new(db, TestSettings.Hasher, _time, generate);

    private static async Task<Member> AddMemberAsync(BudgetDbContext db, MemberRole role = MemberRole.Member)
    {
        var member = new Member { DisplayName = TestData.Unique("Pairing member"), Role = role };
        db.Members.Add(member);
        await db.SaveChangesAsync(Ct);
        return member;
    }

    private async Task<(Guid MemberId, string Code)> IssueCommittedCodeAsync()
    {
        await using var db = postgres.CreateContext();
        var member = await AddMemberAsync(db);
        var issued = await Service(db).IssueAsync(member.Id, createdBy: null, Ct);
        return (member.Id, issued.Code);
    }

    /// <summary>Makes inserting a device fail, after the code has already been claimed.</summary>
    private sealed class FailDeviceInserts : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
            eventData.Context!.ChangeTracker.Entries<Device>().Any(e => e.State == EntityState.Added)
                ? throw new InvalidOperationException("Simulated failure while saving the device.")
                : base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    /// <summary>A valid code that no other test will draw.</summary>
    private static string UniqueCode() => PairingCodes.Generate();
}
