using System.Net;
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
    public void Pairing_attempts_are_capped_in_total_whatever_the_address()
    {
        using var limiter = RateLimiting.CreateGlobalLimiter();
        var granted = Enumerable.Range(0, RateLimiting.PairingAttemptsPerMinuteInTotal + 1)
            .Select(i =>
            {
                var http = From($"198.51.100.{i % 250}");
                http.Request.Path = "/api/pairing/redeem";
                using var lease = limiter.AttemptAcquire(http);
                return lease.IsAcquired;
            })
            .ToList();

        Assert.All(granted.Take(RateLimiting.PairingAttemptsPerMinuteInTotal), Assert.True);
        Assert.False(granted[^1]);
    }

    [Fact]
    public void Other_endpoints_are_not_capped_by_the_pairing_total()
    {
        using var limiter = RateLimiting.CreateGlobalLimiter();
        var http = new DefaultHttpContext();
        http.Request.Path = "/health";

        for (var i = 0; i < RateLimiting.PairingAttemptsPerMinuteInTotal * 2; i++)
        {
            using var lease = limiter.AttemptAcquire(http);
            Assert.True(lease.IsAcquired);
        }
    }

    private static DefaultHttpContext From(string address)
    {
        var http = new DefaultHttpContext();
        http.Connection.RemoteIpAddress = IPAddress.Parse(address);
        return http;
    }
}
