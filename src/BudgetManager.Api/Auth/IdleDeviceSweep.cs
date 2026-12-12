using BudgetManager.Infrastructure.Auth;

namespace BudgetManager.Api.Auth;

/// <summary>Revokes idle devices every hour (D15). The first sweep runs an hour after startup.</summary>
internal sealed partial class IdleDeviceSweep(IServiceScopeFactory scopes, TimeProvider time, ILogger<IdleDeviceSweep> logger)
    : BackgroundService
{
    internal static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    // Created with the service, not in ExecuteAsync (which .NET 10 runs on a background thread), so the hours
    // count from startup. A tick nobody is waiting for yet is kept for the next wait.
    private readonly PeriodicTimer _timer = new(Interval, time);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // The loop ends only by cancellation: stopping the host (a normal stop) or disposing this service.
        while (true)
        {
            await _timer.WaitForNextTickAsync(stoppingToken);
            await SweepOnceAsync(stoppingToken);
        }
    }

    public override void Dispose()
    {
        base.Dispose(); // cancels the loop first, so it never sees a disposed timer
        _timer.Dispose();
    }

    /// <summary>One sweep. A failure (e.g. the database is briefly down) is logged and the next hour retries.</summary>
    internal async Task SweepOnceAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IdleDevices>().RevokeAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogSweepFailed(logger, exception);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "The idle device sweep failed; it will run again in an hour.")]
    private static partial void LogSweepFailed(ILogger logger, Exception exception);
}
