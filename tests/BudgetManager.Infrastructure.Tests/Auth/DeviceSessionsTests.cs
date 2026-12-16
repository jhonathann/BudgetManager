using System.Data.Common;
using BudgetManager.Domain.Members;
using BudgetManager.Infrastructure.Auth;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace BudgetManager.Infrastructure.Tests.Auth;

/// <summary>Rotation runs its own transaction, so these tests commit and keep apart with unique members.</summary>
public class DeviceSessionsTests(PostgresFixture postgres)
{
    private static readonly DateTimeOffset Start = new(2026, 3, 1, 12, 0, 0, TimeSpan.Zero);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly FakeTimeProvider _time = new(Start);

    // ---- The normal flow

    [Fact]
    public async Task A_device_idle_too_long_is_revoked_instead_of_signed_in()
    {
        var device = await PairDeviceAsync();
        _time.Advance(Device.IdleLimit + TimeSpan.FromSeconds(1));
        var logger = new CapturingLogger<DeviceSessions>();

        await using (var db = postgres.CreateContext())
        {
            Assert.Null(await new DeviceSessions(db, _time, logger).RotateAsync(device.Token, Ct));
        }

        var stored = await DeviceAsync(device.DeviceId);
        Assert.Equal((_time.GetUtcNow(), RevocationReason.Idle), (stored.RevokedAt!.Value, stored.RevokedReason!.Value));
        Assert.Null(stored.PendingTokenHash); // no new token was issued
        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Information, entry.Level);
        Assert.Contains(device.DeviceId.ToString(), entry.Message, StringComparison.Ordinal);
        Assert.Contains("90.00:00:01", entry.Message, StringComparison.Ordinal); // how long it was unused
    }

    [Fact]
    public async Task Signing_in_within_the_idle_limit_works_and_restarts_it()
    {
        var device = await PairDeviceAsync();
        _time.Advance(Device.IdleLimit); // exactly at the limit: still allowed

        var first = await RotateAsync(device.Token);
        _time.Advance(Device.IdleLimit);
        var second = await RotateAsync(first!.DeviceToken); // counted from the last sign-in, not from pairing

        Assert.NotNull(second);
        Assert.Null((await DeviceAsync(device.DeviceId)).RevokedAt);
    }


    [Fact]
    public async Task The_first_sign_in_issues_a_pending_token_and_keeps_the_current_one()
    {
        var device = await PairDeviceAsync(MemberRole.Admin);
        _time.Advance(TimeSpan.FromMinutes(5));

        var session = await RotateAsync(device.Token);

        Assert.NotNull(session);
        Assert.Equal((device.DeviceId, device.MemberId, MemberRole.Admin), (session.DeviceId, session.MemberId, session.Role));
        var stored = await DeviceAsync(device.DeviceId);
        Assert.Equal(DeviceTokens.Hash(device.Token), stored.TokenHash);
        Assert.Equal(DeviceTokens.Hash(session.DeviceToken), stored.PendingTokenHash);
        Assert.Equal(_time.GetUtcNow(), stored.TokenRotatedAt);
        Assert.Equal(_time.GetUtcNow(), stored.LastSeenAt);
        Assert.Empty(await RetiredAsync(device.DeviceId));
    }

    [Fact]
    public async Task Using_the_pending_token_makes_it_current_and_retires_the_old_one()
    {
        var device = await PairDeviceAsync();
        var first = await RotateAsync(device.Token);
        _time.Advance(TimeSpan.FromMinutes(15));

        var second = await RotateAsync(first!.DeviceToken);

        Assert.NotNull(second);
        var stored = await DeviceAsync(device.DeviceId);
        Assert.Equal(DeviceTokens.Hash(first.DeviceToken), stored.TokenHash);
        Assert.Equal(DeviceTokens.Hash(second.DeviceToken), stored.PendingTokenHash);
        var retired = Assert.Single(await RetiredAsync(device.DeviceId));
        Assert.Equal(DeviceTokens.Hash(device.Token), retired.TokenHash);
        Assert.Equal(_time.GetUtcNow(), retired.RetiredAt);
        Assert.Null(stored.RepeatedSignInAt); // normal use raises no flag
    }

    [Fact]
    public async Task A_lost_response_is_harmless_the_current_token_still_works_hours_later()
    {
        // The app was killed after the server answered: the pending token never reached the device.
        var device = await PairDeviceAsync();
        var lost = await RotateAsync(device.Token);
        _time.Advance(TimeSpan.FromHours(5));

        var logger = new CapturingLogger<DeviceSessions>();
        DeviceSession? retried;
        await using (var db = postgres.CreateContext())
        {
            retried = await new DeviceSessions(db, _time, logger).RotateAsync(device.Token, Ct);
        }

        Assert.NotNull(retried);
        var stored = await DeviceAsync(device.DeviceId);
        Assert.Null(stored.RevokedAt);
        Assert.Equal(_time.GetUtcNow(), stored.RepeatedSignInAt); // visible on the Devices view
        var warning = Assert.Single(logger.Entries);
        Assert.Contains("signed in again", warning.Message, StringComparison.Ordinal);
        Assert.Contains("05:00:00", warning.Message, StringComparison.Ordinal); // how old the unused token was
        Assert.DoesNotContain(device.Token, warning.Message, StringComparison.Ordinal);
        Assert.Equal(DeviceTokens.Hash(lost!.DeviceToken), Assert.Single(await RetiredAsync(device.DeviceId)).TokenHash);
        Assert.NotNull(await RotateAsync(retried.DeviceToken)); // the new pending token works
    }

    // ---- Theft detection

    [Fact]
    public async Task A_retired_token_coming_back_revokes_the_device_for_token_reuse()
    {
        var device = await PairDeviceAsync();
        var pending = await RotateAsync(device.Token);
        await RotateAsync(pending!.DeviceToken); // device.Token is now retired
        _time.Advance(TimeSpan.FromDays(3));

        Assert.Null(await RotateAsync(device.Token));

        var stored = await DeviceAsync(device.DeviceId);
        Assert.Equal(_time.GetUtcNow(), stored.RevokedAt);
        Assert.Equal(RevocationReason.TokenReuse, stored.RevokedReason);
        Assert.Null(await RotateAsync(pending.DeviceToken)); // locked out entirely
    }

    [Fact]
    public async Task A_thief_using_the_current_token_is_caught_when_the_real_device_uses_its_pending_token()
    {
        var device = await PairDeviceAsync();
        var real = await RotateAsync(device.Token);   // the real device holds a pending token
        var thief = await RotateAsync(device.Token);  // a copy of the current token is used: the real pending token is retired
        Assert.NotNull(thief);

        Assert.Null(await RotateAsync(real!.DeviceToken));

        Assert.Equal(RevocationReason.TokenReuse, (await DeviceAsync(device.DeviceId)).RevokedReason);
        Assert.Null(await RotateAsync(thief.DeviceToken));
    }

    [Fact]
    public async Task A_thief_who_moves_on_is_caught_when_the_real_device_comes_back()
    {
        var device = await PairDeviceAsync();
        var thief1 = await RotateAsync(device.Token);
        await RotateAsync(thief1!.DeviceToken);        // the thief promotes its token: device.Token is retired
        _time.Advance(TimeSpan.FromMinutes(10));

        Assert.Null(await RotateAsync(device.Token));  // the real device comes back

        Assert.Equal(RevocationReason.TokenReuse, (await DeviceAsync(device.DeviceId)).RevokedReason);
    }

    [Fact]
    public async Task A_token_retired_many_rotations_ago_still_revokes_the_device()
    {
        var device = await PairDeviceAsync();
        var token = device.Token;
        for (var i = 0; i < 4; i++)
        {
            var pending = await RotateAsync(token);
            token = (await RotateAsync(pending!.DeviceToken))!.DeviceToken;
        }

        Assert.Null(await RotateAsync(device.Token));

        Assert.NotNull((await DeviceAsync(device.DeviceId)).RevokedAt);
    }

    [Fact]
    public async Task A_revocation_for_reuse_is_logged_without_the_token()
    {
        var device = await PairDeviceAsync();
        var pending = await RotateAsync(device.Token);
        await RotateAsync(pending!.DeviceToken);
        var logger = new CapturingLogger<DeviceSessions>();

        await using (var db = postgres.CreateContext())
        {
            Assert.Null(await new DeviceSessions(db, _time, logger).RotateAsync(device.Token, Ct));
        }

        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Contains(device.DeviceId.ToString(), entry.Message, StringComparison.Ordinal);
        Assert.Contains(device.MemberId.ToString(), entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(device.Token, entry.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("FROM device_retired_tokens r")]         // before looking the token up
    [InlineData("revoked_reason = 'token_reuse'")]      // before the revocation statement runs
    public async Task A_revocation_is_kept_even_if_the_caller_goes_away(string cancelBefore)
    {
        var device = await PairDeviceAsync();
        var pending = await RotateAsync(device.Token);
        await RotateAsync(pending!.DeviceToken);
        using var caller = new CancellationTokenSource();
        var options = new DbContextOptionsBuilder<BudgetDbContext>();
        BudgetDatabase.Configure(options, postgres.ConnectionString);
        options.AddInterceptors(new CancelBefore(cancelBefore, caller));

        await using (var db = new BudgetDbContext(options.Options))
        {
            Assert.Null(await new DeviceSessions(db, _time, NullLogger<DeviceSessions>.Instance).RotateAsync(device.Token, caller.Token));
        }

        Assert.True(caller.IsCancellationRequested);
        Assert.Equal(RevocationReason.TokenReuse, (await DeviceAsync(device.DeviceId)).RevokedReason);
    }

    // ---- Refusals that revoke nothing

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("too-short")]
    [InlineData("abcdefghijklmnopqrstuvwxyzABCDEFGHIJ+/01234")] // right length, not URL-safe
    public async Task Malformed_tokens_are_rejected(string? token) =>
        Assert.Null(await RotateAsync(token));

    [Fact]
    public async Task Well_formed_but_unknown_tokens_are_rejected() =>
        Assert.Null(await RotateAsync(DeviceTokens.Generate()));

    [Fact]
    public async Task A_revoked_device_cannot_sign_in_and_its_reason_is_kept()
    {
        var device = await PairDeviceAsync();
        var pending = await RotateAsync(device.Token);
        await RotateAsync(pending!.DeviceToken);
        await RevokeByAdminAsync(device.DeviceId);

        Assert.Null(await RotateAsync(pending.DeviceToken)); // current token
        Assert.Null(await RotateAsync(device.Token));        // retired token

        Assert.Equal(RevocationReason.Admin, (await DeviceAsync(device.DeviceId)).RevokedReason);
    }

    [Fact]
    public async Task A_deactivated_members_tokens_are_rejected_without_revoking()
    {
        var device = await PairDeviceAsync();
        var pending = await RotateAsync(device.Token);
        await RotateAsync(pending!.DeviceToken);
        await using (var db = postgres.CreateContext())
        {
            await db.Members.Where(m => m.Id == device.MemberId).ExecuteUpdateAsync(s => s.SetProperty(m => m.DeactivatedAt, Start), Ct);
        }

        Assert.Null(await RotateAsync(pending.DeviceToken)); // current token
        Assert.Null(await RotateAsync(device.Token));        // retired token

        Assert.Null((await DeviceAsync(device.DeviceId)).RevokedAt);
    }

    // ---- Concurrency: the device row lock (set up deterministically)

    [Fact]
    public async Task A_sign_in_waiting_on_the_device_sees_a_revocation_made_meanwhile()
    {
        var device = await PairDeviceAsync();
        await using var other = postgres.CreateContext();
        await using var otherTransaction = await other.Database.BeginTransactionAsync(Ct);
        await other.Database.ExecuteSqlAsync($"SELECT id FROM devices WHERE id = {device.DeviceId} FOR UPDATE", Ct);

        var signIn = RotateAsync(device.Token);
        await PostgresFixture.WaitUntilBlockedAsync(postgres.ConnectionString, "FOR UPDATE OF d", Ct);
        await other.Database.ExecuteSqlAsync($"UPDATE devices SET revoked_at = now(), revoked_reason = 'admin' WHERE id = {device.DeviceId}", Ct);
        await otherTransaction.CommitAsync(Ct);

        Assert.Null(await signIn);
        Assert.Null((await DeviceAsync(device.DeviceId)).PendingTokenHash);
        Assert.Empty(await RetiredAsync(device.DeviceId));
    }

    [Fact]
    public async Task A_sign_in_waiting_on_the_device_retires_a_pending_token_issued_meanwhile()
    {
        var device = await PairDeviceAsync();
        byte[] issuedMeanwhile = [7, 7, 7, 7];
        await using var other = postgres.CreateContext();
        await using var otherTransaction = await other.Database.BeginTransactionAsync(Ct);
        await other.Database.ExecuteSqlAsync($"SELECT id FROM devices WHERE id = {device.DeviceId} FOR UPDATE", Ct);

        var signIn = RotateAsync(device.Token);
        await PostgresFixture.WaitUntilBlockedAsync(postgres.ConnectionString, "FOR UPDATE OF d", Ct);
        await other.Database.ExecuteSqlAsync($"UPDATE devices SET pending_token_hash = {issuedMeanwhile} WHERE id = {device.DeviceId}", Ct);
        await otherTransaction.CommitAsync(Ct);

        var session = await signIn;
        Assert.NotNull(session);
        Assert.Equal(issuedMeanwhile, Assert.Single(await RetiredAsync(device.DeviceId)).TokenHash);
        Assert.Equal(DeviceTokens.Hash(session.DeviceToken), (await DeviceAsync(device.DeviceId)).PendingTokenHash);
    }

    [Fact]
    public async Task A_sign_in_whose_token_is_retired_while_it_waits_revokes_the_device()
    {
        var device = await PairDeviceAsync();
        var pending = await RotateAsync(device.Token);
        await using var other = postgres.CreateContext();
        await using var otherTransaction = await other.Database.BeginTransactionAsync(Ct);
        await other.Database.ExecuteSqlAsync($"SELECT id FROM devices WHERE id = {device.DeviceId} FOR UPDATE", Ct);

        var signIn = RotateAsync(device.Token);
        await PostgresFixture.WaitUntilBlockedAsync(postgres.ConnectionString, "FOR UPDATE OF d", Ct);
        // Meanwhile the pending token is used: it becomes current and device.Token is retired.
        byte[] pendingHash = DeviceTokens.Hash(pending!.DeviceToken), currentHash = DeviceTokens.Hash(device.Token), nextPending = [9, 9, 9];
        await other.Database.ExecuteSqlAsync($"UPDATE devices SET token_hash = {pendingHash}, pending_token_hash = {nextPending} WHERE id = {device.DeviceId}", Ct);
        await other.Database.ExecuteSqlAsync($"INSERT INTO device_retired_tokens (token_hash, device_id, retired_at) VALUES ({currentHash}, {device.DeviceId}, now())", Ct);
        await otherTransaction.CommitAsync(Ct);

        Assert.Null(await signIn);
        Assert.Equal(RevocationReason.TokenReuse, (await DeviceAsync(device.DeviceId)).RevokedReason);
    }

    [Fact]
    public async Task A_revocation_made_by_someone_else_meanwhile_is_kept_and_not_logged_twice()
    {
        var device = await PairDeviceAsync();
        var pending = await RotateAsync(device.Token);
        await RotateAsync(pending!.DeviceToken); // device.Token is retired
        await using var other = postgres.CreateContext();
        await using var otherTransaction = await other.Database.BeginTransactionAsync(Ct);
        await other.Database.ExecuteSqlAsync($"SELECT id FROM devices WHERE id = {device.DeviceId} FOR UPDATE", Ct);
        var logger = new CapturingLogger<DeviceSessions>();
        await using var db = postgres.CreateContext();

        var reuse = new DeviceSessions(db, _time, logger).RotateAsync(device.Token, Ct);
        await PostgresFixture.WaitUntilBlockedAsync(postgres.ConnectionString, "UPDATE devices SET revoked_at", Ct);
        await other.Database.ExecuteSqlAsync($"UPDATE devices SET revoked_at = now(), revoked_reason = 'admin' WHERE id = {device.DeviceId}", Ct);
        await otherTransaction.CommitAsync(Ct);

        Assert.Null(await reuse);
        Assert.Equal(RevocationReason.Admin, (await DeviceAsync(device.DeviceId)).RevokedReason);
        Assert.Empty(logger.Entries);
    }

    // ---- Helpers

    // ---- The per-request check

    [Fact]
    public async Task A_paired_device_of_an_active_member_is_active()
    {
        var device = await PairDeviceAsync();

        Assert.True(await IsActiveAsync(device.DeviceId));
    }

    [Fact]
    public async Task A_revoked_device_is_not_active()
    {
        var device = await PairDeviceAsync();
        await RevokeByAdminAsync(device.DeviceId);

        Assert.False(await IsActiveAsync(device.DeviceId));
    }

    [Fact]
    public async Task A_deactivated_members_device_is_not_active()
    {
        var device = await PairDeviceAsync();
        await using (var db = postgres.CreateContext())
        {
            await db.Members.Where(m => m.Id == device.MemberId).ExecuteUpdateAsync(s => s.SetProperty(m => m.DeactivatedAt, Start), Ct);
        }

        Assert.False(await IsActiveAsync(device.DeviceId));
    }

    [Fact]
    public async Task An_unknown_device_is_not_active() =>
        Assert.False(await IsActiveAsync(Guid.CreateVersion7()));

    [Fact]
    public async Task A_device_whose_members_role_changed_is_not_active_with_the_old_role()
    {
        var device = await PairDeviceAsync(MemberRole.Admin);

        await using var db = postgres.CreateContext();
        var sessions = new DeviceSessions(db, _time, NullLogger<DeviceSessions>.Instance);
        Assert.True(await sessions.IsActiveAsync(device.DeviceId, MemberRole.Admin, Ct));
        Assert.False(await sessions.IsActiveAsync(device.DeviceId, MemberRole.Member, Ct)); // its token says member: re-sign-in
    }

    private async Task<bool> IsActiveAsync(Guid deviceId)
    {
        await using var db = postgres.CreateContext();
        return await new DeviceSessions(db, _time, NullLogger<DeviceSessions>.Instance).IsActiveAsync(deviceId, MemberRole.Member, Ct);
    }

    private async Task<DeviceSession?> RotateAsync(string? token)
    {
        await using var db = postgres.CreateContext();
        return await new DeviceSessions(db, _time, NullLogger<DeviceSessions>.Instance).RotateAsync(token, Ct);
    }

    private async Task<Device> DeviceAsync(Guid deviceId)
    {
        await using var db = postgres.CreateContext();
        return await db.Devices.AsNoTracking().SingleAsync(d => d.Id == deviceId, Ct);
    }

    private async Task<List<RetiredDeviceToken>> RetiredAsync(Guid deviceId)
    {
        await using var db = postgres.CreateContext();
        return await db.RetiredDeviceTokens.AsNoTracking().Where(t => t.DeviceId == deviceId).ToListAsync(Ct);
    }

    private async Task RevokeByAdminAsync(Guid deviceId)
    {
        await using var db = postgres.CreateContext();
        await db.Devices.Where(d => d.Id == deviceId)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.RevokedAt, Start).SetProperty(d => d.RevokedReason, RevocationReason.Admin), Ct);
    }

    // ---- Signing out

    [Fact]
    public async Task Signing_out_revokes_the_device_so_its_token_no_longer_works()
    {
        var device = await PairDeviceAsync();
        var logger = new CapturingLogger<DeviceSessions>();
        _time.Advance(TimeSpan.FromMinutes(5));

        await using (var db = postgres.CreateContext())
        {
            await new DeviceSessions(db, _time, logger).SignOutAsync(device.DeviceId);
        }

        await using (var db = postgres.CreateContext())
        {
            var revoked = await db.Devices.SingleAsync(d => d.Id == device.DeviceId, Ct);
            Assert.Equal((Start.AddMinutes(5), RevocationReason.SignedOut), (revoked.RevokedAt!.Value, revoked.RevokedReason!.Value));
            Assert.False(await new DeviceSessions(db, _time, logger).IsActiveAsync(device.DeviceId, MemberRole.Member, Ct));
            Assert.Null(await new DeviceSessions(db, _time, logger).RotateAsync(device.Token, Ct));
        }

        Assert.Contains(logger.Entries, e => e.Message.Contains("signed out", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Signing_out_a_revoked_device_keeps_its_original_time_and_reason()
    {
        var device = await PairDeviceAsync();
        await using (var db = postgres.CreateContext())
        {
            await db.Devices.Where(d => d.Id == device.DeviceId).ExecuteUpdateAsync(
                set => set.SetProperty(d => d.RevokedAt, Start).SetProperty(d => d.RevokedReason, RevocationReason.Admin), Ct);
        }

        var logger = new CapturingLogger<DeviceSessions>();
        _time.Advance(TimeSpan.FromHours(1));
        await using (var db = postgres.CreateContext())
        {
            await new DeviceSessions(db, _time, logger).SignOutAsync(device.DeviceId);
            var revoked = await db.Devices.SingleAsync(d => d.Id == device.DeviceId, Ct);
            Assert.Equal((Start, RevocationReason.Admin), (revoked.RevokedAt!.Value, revoked.RevokedReason!.Value));
        }

        Assert.Empty(logger.Entries);
    }

    private async Task<(Guid DeviceId, Guid MemberId, string Token)> PairDeviceAsync(MemberRole role = MemberRole.Member)
    {
        await using var db = postgres.CreateContext();
        var member = new Member { DisplayName = TestData.Unique("Session member"), Role = role };
        db.Members.Add(member);
        await db.SaveChangesAsync(Ct);
        var pairing = new PairingService(db, TestSettings.Hasher, _time);
        var issued = await pairing.IssueAsync(member.Id, createdBy: null, Ct);
        var paired = await pairing.RedeemAsync(issued.Code, "Phone", DevicePlatform.Android, Ct);
        return (paired!.DeviceId, member.Id, paired.DeviceToken);
    }

    /// <summary>Simulates the client disconnecting just before a given statement runs.</summary>
    private sealed class CancelBefore(string commandFragment, CancellationTokenSource caller) : DbCommandInterceptor
    {
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            CancelIfMatching(command);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            CancelIfMatching(command);
            return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
        }

        private void CancelIfMatching(DbCommand command)
        {
            if (command.CommandText.Contains(commandFragment, StringComparison.Ordinal))
            {
                caller.Cancel();
            }
        }
    }
}
