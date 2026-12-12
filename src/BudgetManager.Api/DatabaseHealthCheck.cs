using BudgetManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace BudgetManager.Api;

/// <summary>
/// Runs <c>SELECT 1</c> on a pooled connection. A failure or the registration's timeout makes the
/// health check service report Unhealthy (503), without exposing any error details.
/// </summary>
internal sealed class DatabaseHealthCheck(BudgetDbContext db) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        await db.Database.ExecuteSqlAsync($"SELECT 1", cancellationToken);
        return HealthCheckResult.Healthy();
    }
}
