using System.Net;
using System.Threading.RateLimiting;
using BudgetManager.Api.Auth;
using Microsoft.AspNetCore.Http;

namespace BudgetManager.Api.Tests.Auth;

public class RateLimitingTests
{
    [Fact]
    public void IPv4_clients_are_told_apart_by_address() =>
        Assert.Equal("203.0.113.7", RateLimiting.PartitionKey(From("203.0.113.7")));

    [Fact]
    public void IPv6_clients_in_the_same_64_block_share_a_limit()
    {
        Assert.Equal("2001:db8:1:2::/64", RateLimiting.PartitionKey(From("2001:db8:1:2:aaaa:bbbb:cccc:dddd")));
        Assert.Equal("2001:db8:1:2::/64", RateLimiting.PartitionKey(From("2001:db8:1:2::1")));
        Assert.Equal("2001:db8:1:3::/64", RateLimiting.PartitionKey(From("2001:db8:1:3::1")));
    }

    [Fact]
    public void IPv4_addresses_written_as_IPv6_count_as_IPv4() =>
        Assert.Equal("203.0.113.7", RateLimiting.PartitionKey(From("::ffff:203.0.113.7")));

    [Fact]
    public void Clients_without_an_address_share_one_limit() =>
        Assert.Equal("unknown", RateLimiting.PartitionKey(new DefaultHttpContext()));

    [Fact]
    public void Each_network_gets_its_pairing_attempts_per_minute()
    {
        using var limiter = RateLimiting.CreateGlobalLimiter();

        var granted = Attempts(limiter, RateLimiting.PairingAttemptsPerMinute + 1, _ => "203.0.113.7");

        Assert.All(granted.Take(RateLimiting.PairingAttemptsPerMinute), Assert.True);
        Assert.False(granted[^1]);
        Assert.True(Attempts(limiter, 1, _ => "203.0.113.8").Single());
    }

    [Fact]
    public void Pairing_attempts_are_capped_in_total_whatever_the_address()
    {
        using var limiter = RateLimiting.CreateGlobalLimiter();

        var granted = Attempts(limiter, RateLimiting.PairingAttemptsPerMinuteInTotal + 1, i => $"198.51.100.{i % 250}");

        Assert.All(granted.Take(RateLimiting.PairingAttemptsPerMinuteInTotal), Assert.True);
        Assert.False(granted[^1]);
    }

    [Fact]
    public void Attempts_refused_per_network_dont_use_up_the_total()
    {
        using var limiter = RateLimiting.CreateGlobalLimiter();

        // One network floods: only its first 5 count toward the total.
        Attempts(limiter, RateLimiting.PairingAttemptsPerMinuteInTotal * 2, _ => "203.0.113.7");
        var others = Attempts(limiter, RateLimiting.PairingAttemptsPerMinuteInTotal - RateLimiting.PairingAttemptsPerMinute + 1,
            i => $"198.51.100.{i}");

        Assert.All(others.SkipLast(1), Assert.True);
        Assert.False(others[^1]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Only_endpoints_marked_as_pairing_are_limited(bool withEndpoint)
    {
        using var limiter = RateLimiting.CreateGlobalLimiter();
        var http = From("203.0.113.7");
        if (withEndpoint)
        {
            http.SetEndpoint(new Endpoint(null, EndpointMetadataCollection.Empty, "other"));
        }

        for (var i = 0; i < RateLimiting.PairingAttemptsPerMinuteInTotal * 2; i++)
        {
            using var lease = limiter.AttemptAcquire(http);
            Assert.True(lease.IsAcquired);
        }
    }

    private static List<bool> Attempts(PartitionedRateLimiter<HttpContext> limiter, int count, Func<int, string> address) =>
        [.. Enumerable.Range(0, count).Select(i =>
        {
            var http = From(address(i));
            http.SetEndpoint(new Endpoint(null, new EndpointMetadataCollection(RateLimiting.PairingAttempt.Instance), "pairing"));
            using var lease = limiter.AttemptAcquire(http);
            return lease.IsAcquired;
        })];

    private static DefaultHttpContext From(string address)
    {
        var http = new DefaultHttpContext();
        http.Connection.RemoteIpAddress = IPAddress.Parse(address);
        return http;
    }
}
