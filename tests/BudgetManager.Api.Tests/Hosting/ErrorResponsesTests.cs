using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using BudgetManager.Api.Hosting;
using BudgetManager.Api.Tests.Auth;
using BudgetManager.Contracts;
using BudgetManager.Contracts.Auth;
using BudgetManager.Domain.Members;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BudgetManager.Api.Tests.Hosting;

/// <summary>Every error is a problem document with the usual headers (D25), written in one place.</summary>
public class ErrorResponsesTests(PostgresFixture postgres)
{
    // Port 1 has nothing listening, so connecting fails fast.
    private const string UnreachableDatabase = "Host=127.0.0.1;Port=1;Database=none;Username=none;Password=none;Timeout=2";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("application/json")]
    [InlineData("text/html")] // a client that asks for something else still gets the problem, as JSON
    public async Task Each_kind_of_refusal_is_a_problem_with_the_usual_headers(string accept)
    {
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var admin = await AuthTestData.SignedInAsync(postgres, factory, MemberRole.Admin, Ct);
        admin.Client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue(accept));

        using var invalid = await admin.Client.PostAsJsonAsync(Uri("/api/pairing/redeem"), new RedeemPairingCodeRequest("ZZZZ-ZZZZ", " ", DevicePlatform.Web), ContractJson.Options, Ct);
        using var missing = await admin.Client.PostAsync(Uri($"/api/members/{Guid.CreateVersion7()}/deactivate"), null, Ct);
        using var conflict = await admin.Client.PostAsJsonAsync(Uri($"/api/members/{admin.MemberId}/role"), new ChangeRoleRequest(MemberRole.Member), ContractJson.Options, Ct);
        using var taken = await admin.Client.PostAsJsonAsync(Uri("/api/members"), new AddMemberRequest(admin.Name), ContractJson.Options, Ct);

        await AssertProblemAsync(invalid, HttpStatusCode.BadRequest, title: null, field: ("deviceName", "A device name needs 1 to 100 characters."));
        await AssertProblemAsync(missing, HttpStatusCode.NotFound, "No such member.", field: null);
        await AssertProblemAsync(conflict, HttpStatusCode.Conflict, "You can't change your own role.", field: null);
        var takenMessage = $"A member named '{admin.Name}' already exists.";
        await AssertProblemAsync(taken, HttpStatusCode.Conflict, takenMessage, field: ("displayName", takenMessage)); // shown at the name field
    }

    [Fact]
    public async Task An_unexpected_failure_is_a_500_problem_without_details()
    {
        // The database is down: pairing (anonymous, so no sign-in check runs first) fails deep in the service.
        await using var factory = Production(UnreachableDatabase);
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(Uri("/api/pairing/redeem"), new RedeemPairingCodeRequest("ZZZZ-ZZZZ", "Phone", DevicePlatform.Web), ContractJson.Options, Ct);

        await AssertProblemAsync(response, HttpStatusCode.InternalServerError, "An error occurred while processing your request.", field: null);
        Assert.DoesNotContain("Npgsql", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task In_development_an_unexpected_failure_shows_its_details()
    {
        await using var factory = new ApiFactory(UnreachableDatabase); // Development
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(Uri("/api/pairing/redeem"), new RedeemPairingCodeRequest("ZZZZ-ZZZZ", "Phone", DevicePlatform.Web), ContractJson.Options, Ct);

        // Passed on to the developer error page, which (for a client that doesn't ask for HTML) writes a problem
        // with the exception in it.
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Contains("Npgsql", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string? title, (string Name, string Message)? field)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal("no-store", response.Headers.CacheControl!.ToString());
        Assert.Equal(SecurityHeaders.ContentSecurityPolicy, Assert.Single(response.Headers.GetValues("Content-Security-Policy")));
        var problem = (await response.Content.ReadFromJsonAsync<HttpValidationProblemDetails>(ContractJson.Options, Ct))!;
        if (title is not null)
        {
            Assert.Equal(title, problem.Title);
        }

        Assert.Equal((int)status, problem.Status);
        Assert.Equal(field is { } f ? new[] { f.Name } : [], problem.Errors.Keys);
        if (field is { } named)
        {
            Assert.Equal([named.Message], problem.Errors[named.Name]);
        }
    }

    private static WebApplicationFactory<Program> Production(string connectionString) =>
        new ApiFactory(connectionString).WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting(ReverseProxy.NetworkSetting, "172.30.0.0/24");
        });

    private static Uri Uri(string path) => new(path, UriKind.Relative);
}
