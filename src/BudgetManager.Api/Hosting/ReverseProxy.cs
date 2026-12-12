using Microsoft.AspNetCore.HttpOverrides;
using IPNetwork = System.Net.IPNetwork;

namespace BudgetManager.Api.Hosting;

/// <summary>
/// The API runs behind Caddy (D26). Caddy's connection is what the API sees, so the client's own address
/// comes from the X-Forwarded-For header Caddy adds. That header is trusted only from Caddy's network and
/// only for one hop: anyone else can write it too, and trusting it from them would let a client pick a new
/// address (and a new rate limit) on every attempt (#15).
/// </summary>
public static class ReverseProxy
{
    /// <summary>The proxy's network in CIDR form, e.g. <c>172.30.0.0/24</c> (the Compose network Caddy is on).</summary>
    public const string NetworkSetting = "ReverseProxy:Network";

    /// <summary>The smallest prefixes accepted: anything wider would trust the header from far more than one proxy.</summary>
    public const int MinimumIPv4Prefix = 8;
    public const int MinimumIPv6Prefix = 16;

    public static IServiceCollection AddBudgetForwardedHeaders(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        var value = configuration[NetworkSetting];
        if (string.IsNullOrWhiteSpace(value))
        {
            // Without it every client would share one rate limit (Caddy's address): refuse to run like that
            // anywhere but Development, where the API is used directly, with no proxy.
            return environment.IsDevelopment()
                ? services
                : throw new InvalidOperationException($"'{NetworkSetting}' must name the reverse proxy's network outside Development, e.g. 172.30.0.0/24.");
        }

        if (!IPNetwork.TryParse(value, out var network))
        {
            throw new InvalidOperationException($"'{NetworkSetting}' must be a network in CIDR form, e.g. 172.30.0.0/24.");
        }

        var minimum = network.BaseAddress.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork ? MinimumIPv4Prefix : MinimumIPv6Prefix;
        if (network.PrefixLength < minimum)
        {
            // 0.0.0.0/0 would trust the header from everyone: the same as not checking at all.
            throw new InvalidOperationException($"'{NetworkSetting}' is too wide ({network}); name the proxy's own network, at least /{minimum}.");
        }

        return services.Configure<ForwardedHeadersOptions>(options => Configure(options, network));
    }

    /// <summary>Trust X-Forwarded-For and -Proto from <paramref name="proxy"/> only, one hop.</summary>
    internal static void Configure(ForwardedHeadersOptions options, IPNetwork proxy)
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.ForwardLimit = 1;

        // Replaces the defaults (loopback) with the proxy's network. Never leave both lists empty: that
        // would trust the header from anyone.
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
        options.KnownIPNetworks.Add(proxy);
    }
}
