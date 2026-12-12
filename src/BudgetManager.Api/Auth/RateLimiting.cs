using System.Threading.RateLimiting;

namespace BudgetManager.Api.Auth;

/// <summary>
/// Limits pairing attempts per client address: 5 per minute. With 40-bit codes that live 10 minutes,
/// guessing a code this way is hopeless.
/// </summary>
public static class RateLimiting
{
    public const int PairingAttemptsPerMinute = 5;

    public static IServiceCollection AddBudgetRateLimiting(this IServiceCollection services) =>
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy(PairingEndpoints.RateLimitPolicy, http => RateLimitPartition.GetFixedWindowLimiter(
                PartitionKey(http),
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = PairingAttemptsPerMinute,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                }));
        });

    /// <summary>
    /// The client's address. Behind the reverse proxy this needs forwarded headers configured (#15);
    /// without an address, all such clients share one limit.
    /// </summary>
    internal static string PartitionKey(HttpContext http) =>
        http.Connection.RemoteIpAddress?.ToString() ?? "unknown";
}
