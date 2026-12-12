using System.Net;
using System.Net.Sockets;
using System.Threading.RateLimiting;

namespace BudgetManager.Api.Auth;

/// <summary>
/// Limits pairing attempts: 5 per minute per client network, and 100 per minute in total. With 40-bit
/// codes that live 10 minutes, guessing a code is hopeless either way; the total cap also bounds the
/// database work an anonymous caller can cause.
/// </summary>
public static class RateLimiting
{
    public const int PairingAttemptsPerMinute = 5;
    public const int PairingAttemptsPerMinuteInTotal = 100;

    /// <summary>Sign-ins per client network. Device tokens can't be guessed; this only bounds the work.</summary>
    public const int TokenRequestsPerMinute = 30;

    public static IServiceCollection AddBudgetRateLimiting(this IServiceCollection services) =>
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.GlobalLimiter = CreateGlobalLimiter();
            options.AddPolicy(PairingEndpoints.RateLimitPolicy, http => RateLimitPartition.GetFixedWindowLimiter(
                PartitionKey(http),
                _ => PerMinute(PairingAttemptsPerMinute)));
            options.AddPolicy(SessionEndpoints.RateLimitPolicy, http => RateLimitPartition.GetFixedWindowLimiter(
                PartitionKey(http),
                _ => PerMinute(TokenRequestsPerMinute)));
        });

    /// <summary>The total cap for pairing endpoints, whatever the client address. Other endpoints are not limited here.</summary>
    internal static PartitionedRateLimiter<HttpContext> CreateGlobalLimiter() =>
        PartitionedRateLimiter.Create<HttpContext, string>(http => http.Request.Path.StartsWithSegments("/api/pairing")
            ? RateLimitPartition.GetFixedWindowLimiter("pairing", _ => PerMinute(PairingAttemptsPerMinuteInTotal))
            : RateLimitPartition.GetNoLimiter("other"));

    /// <summary>
    /// The client's network: an IPv4 address, or an IPv6 address's /64 block (one customer usually holds a
    /// whole /64, so per-address limits would be easy to dodge). Behind the reverse proxy the address comes
    /// from its X-Forwarded-For, trusted from the proxy only (ReverseProxy); without an address, all such
    /// clients share one limit.
    /// </summary>
    internal static string PartitionKey(HttpContext http)
    {
        var address = http.Connection.RemoteIpAddress;
        if (address is null)
        {
            return "unknown";
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (address.AddressFamily != AddressFamily.InterNetworkV6)
        {
            return address.ToString();
        }

        var bytes = address.GetAddressBytes();
        Array.Clear(bytes, 8, 8);
        return $"{new IPAddress(bytes)}/64";
    }

    private static FixedWindowRateLimiterOptions PerMinute(int permits) => new()
    {
        PermitLimit = permits,
        Window = TimeSpan.FromMinutes(1),
        QueueLimit = 0,
    };
}
