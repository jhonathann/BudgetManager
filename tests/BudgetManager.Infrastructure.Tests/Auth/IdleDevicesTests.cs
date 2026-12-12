using BudgetManager.Domain.Members;
using BudgetManager.Infrastructure.Auth;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace BudgetManager.Infrastructure.Tests.Auth;

/// <summary>The sweep updates every device in its database, so each test gets a database of its own.</summary>
public class IdleDevicesTests(PostgresFixture postgres)
{
    private static readonly DateTimeOffset Now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly FakeTimeProvider _time = new(Now);

    [Fact]
    public async Task Revokes_devices_unused_for_longer_than_the_limit()
    {
        await using var db = new BudgetDbContext(BudgetDatabase.CreateOptions(await postgres.CreateDatabaseAsync()));
        var member = new Member { DisplayName = "Luis", Role = MemberRole.Member };
        var longAgo = Now - Device.IdleLimit;
        var idle = AddDevice(db, member, 1, lastSeen: longAgo.AddSeconds(-1));
        var neverSignedIn = AddDevice(db, member, 2, lastSeen: null, created: longAgo.AddDays(-1));
        var atTheLimit = AddDevice(db, member, 3, lastSeen: longAgo);
        var recent = AddDevice(db, member, 4, lastSeen: Now.AddDays(-1), created: longAgo.AddDays(-1));
        var revokedEarlier = AddDevice(db, member, 5, lastSeen: longAgo.AddDays(-9));
        revokedEarlier.RevokedAt = longAgo.AddDays(-8);
        revokedEarlier.RevokedReason = RevocationReason.Admin;
        await db.SaveChangesAsync(Ct);
        var logger = new CapturingLogger<IdleDevices>();

        var revoked = await new IdleDevices(db, _time, logger).RevokeAsync(Ct);

        Assert.Equal(2, revoked);
        var stored = await db.Devices.AsNoTracking().ToDictionaryAsync(d => d.Id, Ct);
        foreach (var device in new[] { idle, neverSignedIn })
        {
            Assert.Equal((Now, RevocationReason.Idle), (stored[device.Id].RevokedAt!.Value, stored[device.Id].RevokedReason!.Value));
        }

        Assert.Null(stored[atTheLimit.Id].RevokedAt);
        Assert.Null(stored[recent.Id].RevokedAt);
        Assert.Equal(RevocationReason.Admin, stored[revokedEarlier.Id].RevokedReason); // keeps its reason and time
        Assert.Equal(longAgo.AddDays(-8), stored[revokedEarlier.Id].RevokedAt);
        Assert.Equal(2, logger.Entries.Count);
        Assert.All(logger.Entries, e => Assert.Equal(LogLevel.Information, e.Level));
        Assert.Contains(logger.Entries, e => e.Message.Contains(neverSignedIn.Id.ToString(), StringComparison.Ordinal)
                                             && e.Message.Contains("91.00:00:00", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Running_again_revokes_nothing_new()
    {
        await using var db = new BudgetDbContext(BudgetDatabase.CreateOptions(await postgres.CreateDatabaseAsync()));
        var member = new Member { DisplayName = "Luis", Role = MemberRole.Member };
        var idle = AddDevice(db, member, 1, lastSeen: Now - Device.IdleLimit - TimeSpan.FromDays(1));
        await db.SaveChangesAsync(Ct);
        var sweep = new IdleDevices(db, _time, new CapturingLogger<IdleDevices>());
        await sweep.RevokeAsync(Ct);
        _time.Advance(TimeSpan.FromHours(1));

        Assert.Equal(0, await sweep.RevokeAsync(Ct));
        Assert.Equal(Now, (await db.Devices.AsNoTracking().SingleAsync(d => d.Id == idle.Id, Ct)).RevokedAt);
    }

    private static Device AddDevice(BudgetDbContext db, Member member, byte n, DateTimeOffset? lastSeen, DateTimeOffset? created = null)
    {
        var device = new Device
        {
            Member = member,
            Name = $"Device {n}",
            TokenHash = [n],
            TokenRotatedAt = lastSeen ?? created!.Value,
            LastSeenAt = lastSeen,
            CreatedAt = created ?? lastSeen!.Value,
        };
        db.Devices.Add(device);
        return device;
    }
}
