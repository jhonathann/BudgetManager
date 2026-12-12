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
        var device = new Device
        {
            Member = new Member { DisplayName = "Luis", Role = MemberRole.Member },
            Name = "Lost phone",
            TokenHash = [1],
            TokenRotatedAt = _time.GetUtcNow() - Device.IdleLimit,
            LastSeenAt = _time.GetUtcNow() - Device.IdleLimit, // idle once any time passes
            CreatedAt = _time.GetUtcNow() - Device.IdleLimit,
        };
        db.Devices.Add(device);
        await db.SaveChangesAsync(Ct);
        using var sweep = new IdleDeviceSweep(services.GetRequiredService<IServiceScopeFactory>(), _time, NullLogger<IdleDeviceSweep>.Instance);

        await sweep.StartAsync(Ct);
        _time.Advance(IdleDeviceSweep.Interval);

        var revokedAt = await WaitForRevocationAsync(db, device.Id);
        await sweep.StopAsync(Ct);
        Assert.Equal(_time.GetUtcNow(), revokedAt);
    }

    [Fact]
    public async Task A_failed_sweep_is_logged_and_retried_next_hour()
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

    private static async Task<DateTimeOffset> WaitForRevocationAsync(BudgetDbContext db, Guid deviceId)
    {
        // The sweep runs on the timer's thread; give it a few seconds to land.
        for (var attempt = 0; attempt < 100; attempt++)
        {
            var revokedAt = await db.Devices.AsNoTracking().Where(d => d.Id == deviceId).Select(d => d.RevokedAt).SingleAsync(Ct);
            if (revokedAt is { } at)
            {
                return at;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(100), Ct);
        }

        throw new TimeoutException("The sweep didn't revoke the idle device.");
    }
}
