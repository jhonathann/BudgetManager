using System.Net;
using BudgetManager.Api.Auth;
using Microsoft.AspNetCore.Http;

namespace BudgetManager.Api.Tests.Auth;

public class RateLimitingTests
{
    [Fact]
    public void Clients_are_told_apart_by_address()
    {
        var http = new DefaultHttpContext();
        http.Connection.RemoteIpAddress = IPAddress.Parse("203.0.113.7");

        Assert.Equal("203.0.113.7", RateLimiting.PartitionKey(http));
    }

    [Fact]
    public void Clients_without_an_address_share_one_limit() =>
        Assert.Equal("unknown", RateLimiting.PartitionKey(new DefaultHttpContext()));
}
