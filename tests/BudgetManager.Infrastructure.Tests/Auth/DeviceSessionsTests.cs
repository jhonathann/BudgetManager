using BudgetManager.Domain.Members;
using BudgetManager.Infrastructure.Auth;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace BudgetManager.Infrastructure.Tests.Auth;

/// <summary>Rotation runs its own transaction, so these tests commit and keep apart with unique members.</summary>
public class DeviceSessionsTests(PostgresFixture postgres)
{
    private static readonly DateTimeOffset Start = new(2026, 3, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan JustInside = DeviceSessions.ReuseGracePeriod - TimeSpan.FromSeconds(1);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly FakeTimeProvider _time = new(Start);

    [Fact]
    public async Task Signing_in_replaces_the_token_and_remembers_the_old_one()
    {
        var device = await PairDeviceAsync(MemberRole.Admin);
        _time.Advance(TimeSpan.FromMinutes(5));

        var session = await RotateAsync(device.Token);

        Assert.NotNull(session);
        Assert.Equal(device.DeviceId, session.DeviceId);
        Assert.Equal(device.MemberId, session.MemberId);
        Assert.Equal(MemberRole.Admin, session.Role);
        Assert.NotEqual(device.Token, session.DeviceToken);
        await using var db = postgres.CreateContext();
        var stored = await db.Devices.SingleAsync(d => d.Id == device.DeviceId, Ct);
        Assert.Equal(DeviceTokens.Hash(session.DeviceToken), stored.TokenHash);
        Assert.Equal(_time.GetUtcNow(), stored.TokenRotatedAt);
        Assert.Equal(_time.GetUtcNow(), stored.LastSeenAt);
        var retired = await db.RetiredDeviceTokens.SingleAsync(t => t.DeviceId == device.DeviceId, Ct);
        Assert.Equal(DeviceTokens.Hash(device.Token), retired.TokenHash);
        Assert.Equal(_time.GetUtcNow(), retired.RetiredAt);
    }

    [Fact]
    public async Task The_new_token_works_for_the_next_sign_in()
    {
        var device = await PairDeviceAsync();
        var first = await RotateAsync(device.Token);
        _time.Advance(TimeSpan.FromMinutes(15));

        var second = await RotateAsync(first!.DeviceToken);

        Assert.Equal(device.DeviceId, second?.DeviceId);
        Assert.Equal(MemberRole.Member, second?.Role);
    }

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
    public async Task A_revoked_device_cannot_sign_in()
    {
        var device = await PairDeviceAsync();
        await SetAsync(db => db.Devices.Where(d => d.Id == device.DeviceId).ExecuteUpdateAsync(s => s.SetProperty(d => d.RevokedAt, Start), Ct));

        Assert.Null(await RotateAsync(device.Token));
    }

    [Fact]
    public async Task A_deactivated_members_device_cannot_sign_in_and_is_not_revoked()
    {
        var device = await PairDeviceAsync();
        await SetAsync(db => db.Members.Where(m => m.Id == device.MemberId).ExecuteUpdateAsync(s => s.SetProperty(m => m.DeactivatedAt, Start), Ct));

        Assert.Null(await RotateAsync(device.Token));
        Assert.Null(await RevokedAtAsync(device.DeviceId));
    }

    [Fact]
    public async Task A_replaced_token_after_its_grace_period_revokes_the_device()
    {
        var device = await PairDeviceAsync();
        var rotated = await RotateAsync(device.Token);
        _time.Advance(DeviceSessions.ReuseGracePeriod);

        Assert.Null(await RotateAsync(device.Token));

        Assert.Equal(_time.GetUtcNow(), await RevokedAtAsync(device.DeviceId));
        Assert.Null(await RotateAsync(rotated!.DeviceToken)); // the device is locked out entirely
    }

    [Fact]
    public async Task A_token_replaced_several_rotations_ago_still_revokes_the_device()
    {
        // A copied token used twice in a row: the real device's token is now two rotations old.
        var device = await PairDeviceAsync();
        var copy1 = await RotateAsync(device.Token);
        _time.Advance(TimeSpan.FromSeconds(1));
        await RotateAsync(copy1!.DeviceToken);
        _time.Advance(TimeSpan.FromMinutes(10));

        Assert.Null(await RotateAsync(device.Token));

        Assert.NotNull(await RevokedAtAsync(device.DeviceId));
    }

    [Fact]
    public async Task A_retry_within_the_grace_period_gets_a_fresh_token()
    {
        var device = await PairDeviceAsync();
        await RotateAsync(device.Token); // the client never receives this response
        _time.Advance(JustInside);

        var retried = await RotateAsync(device.Token);

        Assert.NotNull(retried);
        Assert.Equal(device.DeviceId, retried.DeviceId);
        Assert.Null(await RevokedAtAsync(device.DeviceId));
        Assert.NotNull(await RotateAsync(retried.DeviceToken));
    }

    [Fact]
    public async Task The_grace_period_is_counted_from_the_replacement_and_never_extended()
    {
        var device = await PairDeviceAsync();
        await RotateAsync(device.Token);
        _time.Advance(JustInside);
        Assert.NotNull(await RotateAsync(device.Token)); // first retry: inside the window

        _time.Advance(TimeSpan.FromSeconds(2));           // 61 s after the token was replaced
        Assert.Null(await RotateAsync(device.Token));     // same old token again: revoked

        Assert.NotNull(await RevokedAtAsync(device.DeviceId));
    }

    [Fact]
    public async Task The_token_superseded_by_a_retry_also_revokes_the_device_if_it_comes_back_later()
    {
        // The token the client never received is remembered too: if it ever shows up after its window, it was copied.
        var device = await PairDeviceAsync();
        var lostInTransit = await RotateAsync(device.Token);
        _time.Advance(JustInside);
        await RotateAsync(device.Token);
        _time.Advance(DeviceSessions.ReuseGracePeriod);

        Assert.Null(await RotateAsync(lostInTransit!.DeviceToken));

        Assert.NotNull(await RevokedAtAsync(device.DeviceId));
    }

    [Fact]
    public async Task Two_sign_ins_with_the_same_token_both_succeed_but_only_the_later_token_lives()
    {
        // Why clients must sign in one at a time: the earlier response's token is already replaced, and using
        // it after its window revokes the device.
        var device = await PairDeviceAsync();
        var first = await RotateAsync(device.Token);
        var second = await RotateAsync(device.Token);
        Assert.NotNull(first);
        Assert.NotNull(second);
        _time.Advance(DeviceSessions.ReuseGracePeriod);

        Assert.Null(await RotateAsync(first.DeviceToken));

        Assert.NotNull(await RevokedAtAsync(device.DeviceId));
    }

    [Fact]
    public async Task A_deactivated_members_replaced_token_is_rejected_without_revoking()
    {
        var device = await PairDeviceAsync();
        await RotateAsync(device.Token);
        await SetAsync(db => db.Members.Where(m => m.Id == device.MemberId).ExecuteUpdateAsync(s => s.SetProperty(m => m.DeactivatedAt, Start), Ct));
        _time.Advance(TimeSpan.FromMinutes(10));

        Assert.Null(await RotateAsync(device.Token));
        Assert.Null(await RevokedAtAsync(device.DeviceId));
    }

    [Fact]
    public async Task A_revoked_devices_replaced_token_is_rejected()
    {
        var device = await PairDeviceAsync();
        await RotateAsync(device.Token);
        await SetAsync(db => db.Devices.Where(d => d.Id == device.DeviceId).ExecuteUpdateAsync(s => s.SetProperty(d => d.RevokedAt, Start), Ct));

        Assert.Null(await RotateAsync(device.Token));
        Assert.Equal(Start, await RevokedAtAsync(device.DeviceId)); // unchanged
    }

    private async Task<DeviceSession?> RotateAsync(string? token)
    {
        await using var db = postgres.CreateContext();
        return await new DeviceSessions(db, _time).RotateAsync(token, Ct);
    }

    private async Task<DateTimeOffset?> RevokedAtAsync(Guid deviceId)
    {
        await using var db = postgres.CreateContext();
        return (await db.Devices.SingleAsync(d => d.Id == deviceId, Ct)).RevokedAt;
    }

    private async Task SetAsync(Func<BudgetDbContext, Task<int>> change)
    {
        await using var db = postgres.CreateContext();
        await change(db);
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
}
