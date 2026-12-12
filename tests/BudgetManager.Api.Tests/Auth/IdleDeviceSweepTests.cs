using BudgetManager.Api.Auth;
using BudgetManager.Domain.Members;
using BudgetManager.Infrastructure.Auth;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Npgsql;

namespace BudgetManager.Api.Tests.Auth;

public class IdleDeviceSweepTests(PostgresFixture postgres)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));

    [Fact]
    public async Task The_api_runs_the_sweep()
    {
        await using var factory = new ApiFactory(postgres.ConnectionString);

        Assert.Single(factory.Services.GetServices<IHostedService>().OfType<IdleDeviceSweep>());
    }

    [Fact]
    public async Task Sweeps_every_hour()
    {
        var database = await postgres.CreateDatabaseAsync();
        await using var services = Services(database);
        await using var db = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var member = new Member { DisplayName = "Luis", Role = MemberRole.Member };
        var start = _time.GetUtcNow();
        var first = AddDevice(db, member, 1, lastSeen: start - Device.IdleLimit); // idle once any time passes
        var second = AddDevice(db, member, 2, lastSeen: start - Device.IdleLimit + TimeSpan.FromMinutes(90)); // idle only after the second hour starts
        await db.SaveChangesAsync(Ct);
        var logger = new CapturingLogger<IdleDeviceSweep>();
        using var sweep = new IdleDeviceSweep(services.GetRequiredService<IServiceScopeFactory>(), _time, logger);

        await sweep.StartAsync(Ct);
        _time.Advance(IdleDeviceSweep.Interval);
        Assert.Equal(start + IdleDeviceSweep.Interval, await WaitForRevocationAsync(db, first.Id, logger));
        Assert.Null(await RevokedAtAsync(db, second.Id));
        _time.Advance(IdleDeviceSweep.Interval);
        Assert.Equal(start + (2 * IdleDeviceSweep.Interval), await WaitForRevocationAsync(db, second.Id, logger));

        await sweep.StopAsync(Ct);
        Assert.Empty(logger.Entries);
    }

    [Fact]
    public async Task Keeps_sweeping_after_a_failure()
    {
        var missing = new NpgsqlConnectionStringBuilder(postgres.ConnectionString) { Database = $"missing_{Guid.NewGuid():N}" };
        await using var services = Services(missing.ConnectionString);
        var logger = new CapturingLogger<IdleDeviceSweep>();
        using var sweep = new IdleDeviceSweep(services.GetRequiredService<IServiceScopeFactory>(), _time, logger);

        await sweep.StartAsync(Ct);
        _time.Advance(IdleDeviceSweep.Interval);
        await WaitForAsync(() => logger.Entries.Count == 1, "the first sweep to fail");
        _time.Advance(IdleDeviceSweep.Interval);
        await WaitForAsync(() => logger.Entries.Count == 2, "the second sweep to run after the failure");

        await sweep.StopAsync(Ct);
        Assert.All(logger.Entries, e => Assert.Equal(LogLevel.Error, e.Level));
    }

    [Fact]
    public async Task A_failed_sweep_is_logged_and_does_not_throw()
    {
        var missing = new NpgsqlConnectionStringBuilder(postgres.ConnectionString) { Database = $"missing_{Guid.NewGuid():N}" };
        await using var services = Services(missing.ConnectionString);
        var logger = new CapturingLogger<IdleDeviceSweep>();
        using var sweep = new IdleDeviceSweep(services.GetRequiredService<IServiceScopeFactory>(), _time, logger);

        await sweep.SweepOnceAsync(Ct); // doesn't throw: the service keeps running

        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.IsType<PostgresException>(entry.Exception);
    }

    [Fact]
    public async Task Stopping_during_a_sweep_is_not_a_failure()
    {
        await using var services = Services(await postgres.CreateDatabaseAsync());
        var logger = new CapturingLogger<IdleDeviceSweep>();
        using var sweep = new IdleDeviceSweep(services.GetRequiredService<IServiceScopeFactory>(), _time, logger);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sweep.SweepOnceAsync(new CancellationToken(canceled: true)));

        Assert.Empty(logger.Entries);
    }

    private ServiceProvider Services(string connectionString)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddBudgetDatabase(connectionString);
        services.AddSingleton<TimeProvider>(_time);
        services.AddScoped<IdleDevices>();
        return services.BuildServiceProvider();
    }

    private static Device AddDevice(BudgetDbContext db, Member member, byte n, DateTimeOffset lastSeen)
    {
        var device = new Device { Member = member, Name = $"Phone {n}", TokenHash = [n], TokenRotatedAt = lastSeen, LastSeenAt = lastSeen, CreatedAt = lastSeen };
        db.Devices.Add(device);
        return device;
    }

    private static Task<DateTimeOffset?> RevokedAtAsync(BudgetDbContext db, Guid deviceId) =>
        db.Devices.AsNoTracking().Where(d => d.Id == deviceId).Select(d => d.RevokedAt).SingleAsync(Ct);

    private static async Task<DateTimeOffset> WaitForRevocationAsync(BudgetDbContext db, Guid deviceId, CapturingLogger<IdleDeviceSweep> logger)
    {
        DateTimeOffset? revokedAt = null;
        await WaitForAsync(
            async () => (revokedAt = await RevokedAtAsync(db, deviceId)) is not null,
            $"the sweep to revoke the idle device. Logged: {string.Join(" | ", logger.Entries.Select(e => $"{e.Level}: {e.Message} {e.Exception}"))}");
        return revokedAt!.Value;
    }

    private static Task WaitForAsync(Func<bool> condition, string what) =>
        WaitForAsync(() => Task.FromResult(condition()), what);

    /// <summary>The sweep runs on the timer's thread; give it a few seconds to land.</summary>
    private static async Task WaitForAsync(Func<Task<bool>> condition, string what)
    {
        for (var attempt = 0; attempt < 100; attempt++)
        {
            if (await condition())
            {
                return;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(100), Ct);
        }

        throw new TimeoutException($"Timed out waiting for {what}");
    }
}
