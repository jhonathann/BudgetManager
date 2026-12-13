using System.Net;
using System.Net.Sockets;
using System.Threading.RateLimiting;

namespace BudgetManager.Api.Auth;

/// <summary>
/// Limits pairing attempts: 5 per minute per client network, and 100 per minute in total. With 40-bit
/// codes that live 10 minutes, guessing a code is hopeless either way; the total cap also bounds the
/// database work an anonymous caller can cause. The per-network limit is checked first, so attempts it
/// refuses don't use up the total: one network can't block pairing for everyone.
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
            options.AddPolicy(SessionEndpoints.RateLimitPolicy, http => RateLimitPartition.GetFixedWindowLimiter(
                PartitionKey(http),
                _ => PerMinute(TokenRequestsPerMinute)));
        });

    /// <summary>
    /// Marks an endpoint as a pairing attempt. The mark, not the path, selects what the pairing limits count,
    /// so moving a route can't switch them off, and requests to paths that don't exist aren't counted.
    /// </summary>
    public static TBuilder RequirePairingLimits<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder => builder.WithMetadata(PairingAttempt.Instance);

    /// <summary>
    /// The pairing limits, per network and then in total, for endpoints marked RequirePairingLimits. A chained
    /// limiter stops at the first refusal, so an attempt refused per network never reaches the total. Routing
    /// runs before the rate limiter, so the request's endpoint is known here.
    /// </summary>
    internal static PartitionedRateLimiter<HttpContext> CreateGlobalLimiter() =>
        PartitionedRateLimiter.CreateChained(
            PartitionedRateLimiter.Create<HttpContext, string>(http => IsPairingAttempt(http)
                ? RateLimitPartition.GetFixedWindowLimiter(PartitionKey(http), _ => PerMinute(PairingAttemptsPerMinute))
                : RateLimitPartition.GetNoLimiter(string.Empty)),
            PartitionedRateLimiter.Create<HttpContext, string>(http => IsPairingAttempt(http)
                ? RateLimitPartition.GetFixedWindowLimiter("pairing", _ => PerMinute(PairingAttemptsPerMinuteInTotal))
                : RateLimitPartition.GetNoLimiter(string.Empty)));

    private static bool IsPairingAttempt(HttpContext http) => http.GetEndpoint()?.Metadata.GetMetadata<PairingAttempt>() is not null;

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

    /// <summary>The mark RequirePairingLimits puts on an endpoint.</summary>
    internal sealed class PairingAttempt
    {
        internal static readonly PairingAttempt Instance = new();

        private PairingAttempt()
        {
        }
    }

    private static FixedWindowRateLimiterOptions PerMinute(int permits) => new()
    {
        PermitLimit = permits,
        Window = TimeSpan.FromMinutes(1),
        QueueLimit = 0,
    };
}
