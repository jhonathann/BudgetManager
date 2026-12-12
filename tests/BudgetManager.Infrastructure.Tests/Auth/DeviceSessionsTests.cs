using BudgetManager.Domain.Members;
using BudgetManager.Infrastructure.Auth;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace BudgetManager.Infrastructure.Tests.Auth;

/// <summary>Rotation runs its own statements, so these tests commit and keep apart with unique members.</summary>
public class DeviceSessionsTests(PostgresFixture postgres)
{
    private static readonly DateTimeOffset Start = new(2026, 3, 1, 12, 0, 0, TimeSpan.Zero);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly FakeTimeProvider _time = new(Start);

    [Fact]
    public async Task Signing_in_rotates_the_device_token()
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
        Assert.Equal(DeviceTokens.Hash(device.Token), stored.PreviousTokenHash);
        Assert.Equal(_time.GetUtcNow(), stored.TokenRotatedAt);
        Assert.Equal(_time.GetUtcNow(), stored.LastSeenAt);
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
    [InlineData("never-issued-token")]
    public async Task Unknown_tokens_are_rejected(string? token) =>
        Assert.Null(await RotateAsync(token));

    [Fact]
    public async Task A_revoked_device_cannot_sign_in()
    {
        var device = await PairDeviceAsync();
        await using (var db = postgres.CreateContext())
        {
            await db.Devices.Where(d => d.Id == device.DeviceId).ExecuteUpdateAsync(set => set.SetProperty(d => d.RevokedAt, Start), Ct);
        }

        Assert.Null(await RotateAsync(device.Token));
    }

    [Fact]
    public async Task A_deactivated_members_device_cannot_sign_in()
    {
        var device = await PairDeviceAsync();
        await using (var db = postgres.CreateContext())
        {
            await db.Members.Where(m => m.Id == device.MemberId).ExecuteUpdateAsync(set => set.SetProperty(m => m.DeactivatedAt, Start), Ct);
        }

        Assert.Null(await RotateAsync(device.Token));
        await using var check = postgres.CreateContext();
        Assert.Null((await check.Devices.SingleAsync(d => d.Id == device.DeviceId, Ct)).RevokedAt);
    }

    [Fact]
    public async Task A_previous_token_used_after_the_grace_period_revokes_the_device()
    {
        var device = await PairDeviceAsync();
        var rotated = await RotateAsync(device.Token);
        _time.Advance(DeviceSessions.ReuseGracePeriod);

        Assert.Null(await RotateAsync(device.Token));

        await using var db = postgres.CreateContext();
        Assert.Equal(_time.GetUtcNow(), (await db.Devices.SingleAsync(d => d.Id == device.DeviceId, Ct)).RevokedAt);
        Assert.Null(await RotateAsync(rotated!.DeviceToken)); // the device is locked out entirely
    }

    [Fact]
    public async Task A_retry_with_the_previous_token_within_the_grace_period_gets_a_fresh_token()
    {
        var device = await PairDeviceAsync();
        var lostInTransit = await RotateAsync(device.Token);
        _time.Advance(DeviceSessions.ReuseGracePeriod - TimeSpan.FromSeconds(1));

        var retried = await RotateAsync(device.Token);

        Assert.NotNull(retried);
        Assert.Equal(device.DeviceId, retried.DeviceId);
        Assert.Null(await RotateAsync(lostInTransit!.DeviceToken)); // superseded, and not "reuse": never seen as previous
        Assert.NotNull(await RotateAsync(retried.DeviceToken));
        await using var db = postgres.CreateContext();
        Assert.Null((await db.Devices.SingleAsync(d => d.Id == device.DeviceId, Ct)).RevokedAt);
    }

    [Fact]
    public async Task A_deactivated_members_previous_token_is_rejected_even_within_the_grace_period()
    {
        var device = await PairDeviceAsync();
        await RotateAsync(device.Token);
        await using (var db = postgres.CreateContext())
        {
            await db.Members.Where(m => m.Id == device.MemberId).ExecuteUpdateAsync(set => set.SetProperty(m => m.DeactivatedAt, Start), Ct);
        }

        Assert.Null(await RotateAsync(device.Token));
    }

    private Task<DeviceSession?> RotateAsync(string? token)
    {
        var db = postgres.CreateContext();
        return RotateAndDisposeAsync();

        async Task<DeviceSession?> RotateAndDisposeAsync()
        {
            await using (db)
            {
                return await new DeviceSessions(db, _time).RotateAsync(token, Ct);
            }
        }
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
