using System.Net;
using System.Net.Http.Json;
using BudgetManager.Api.Auth;
using BudgetManager.Api.Tests.Auth;
using BudgetManager.Contracts;
using BudgetManager.Contracts.Budgeting;
using BudgetManager.Contracts.Categories;
using BudgetManager.Domain.Members;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace BudgetManager.Api.Tests.Budgeting;

/// <summary>Budget allocations over HTTP (#23). The rules are tested on the service; names are made up (D12).</summary>
public sealed class AllocationEndpointTests(PostgresFixture postgres) : IAsyncLifetime
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly CapturingLogger<AdminAudit> _audit = new();
    private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> _factory = null!;
    private ApiFactory _api = null!;
    private AuthTestData.SignedIn _admin = null!;
    private AuthTestData.SignedIn _member = null!;

    public async ValueTask InitializeAsync()
    {
        var database = await postgres.CreateDatabaseAsync();
        _api = new ApiFactory(database);
        _factory = _api.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddSingleton<ILogger<AdminAudit>>(_audit)));
        _admin = await AuthTestData.SignedInAsync(postgres, _factory, MemberRole.Admin, Ct, database);
        _member = await AuthTestData.SignedInAsync(postgres, _factory, MemberRole.Member, Ct, database);
    }

    public async ValueTask DisposeAsync()
    {
        _admin.Dispose();
        _member.Dispose();
        await _factory.DisposeAsync();
        await _api.DisposeAsync();
    }

    [Fact]
    public async Task An_admin_sets_a_months_shares_everyone_reads_them_and_the_save_is_logged()
    {
        var food = await CategoryAsync("Comida");
        var home = await CategoryAsync("Hogar");
        await IncomeAsync(new DateOnly(2026, 12, 15), 4_000_000m);

        using var set = await _admin.Client.PutAsJsonAsync(Uri("/api/allocations/2026-12"),
            new AllocationMonthRequest([new(food, 0.65m), new(home, 0.35m)]), ContractJson.Options, Ct);
        var december = await _member.Client.GetFromJsonAsync<AllocationMonthResponse>(Uri("/api/allocations/2026-12"), ContractJson.Options, Ct);
        var january = await _member.Client.GetFromJsonAsync<AllocationMonthResponse>(Uri("/api/allocations/2027-01"), ContractJson.Options, Ct);

        Assert.Equal(HttpStatusCode.NoContent, set.StatusCode);
        Assert.Equal((new DateOnly(2026, 12, 1), (DateOnly?)new DateOnly(2026, 12, 1), 4_000_000m), (december!.Month, december.SharesFrom, december.Income));
        Assert.Equal([("Comida", 0.65m), ("Hogar", 0.35m)], december.Categories.Select(c => (c.Name, c.Share)));
        Assert.Equal(((DateOnly?)new DateOnly(2026, 12, 1), 0m), (january!.SharesFrom, january.Income)); // follows December
        Assert.Equal([$"Admin {_admin.MemberId} (device {_admin.DeviceId}) set the budget shares of 2026-12."], _audit.Entries.Select(e => e.Message));
    }

    [Fact]
    public async Task A_member_reads_but_cant_set_the_shares()
    {
        var food = await CategoryAsync("Comida");

        using var set = await _member.Client.PutAsJsonAsync(Uri("/api/allocations/2026-12"), new AllocationMonthRequest([new(food, 1m)]), ContractJson.Options, Ct);

        Assert.Equal(HttpStatusCode.Forbidden, set.StatusCode);
        Assert.Empty(_audit.Entries);
    }

    [Theory]
    [InlineData("2026-13")]
    [InlineData("diciembre")]
    [InlineData("9999-12")]
    [InlineData("1999-12")]
    public async Task A_month_must_be_given_as_year_and_month(string month)
    {
        using var read = await _member.Client.GetAsync(Uri($"/api/allocations/{month}"), Ct);
        using var set = await _admin.Client.PutAsJsonAsync(Uri($"/api/allocations/{month}"), new AllocationMonthRequest([]), ContractJson.Options, Ct);

        Assert.Equal((HttpStatusCode.BadRequest, HttpStatusCode.BadRequest), (read.StatusCode, set.StatusCode));
        Assert.Equal(["month"], (await read.Content.ReadFromJsonAsync<HttpValidationProblemDetails>(ContractJson.Options, Ct))!.Errors.Keys);
        Assert.Equal(["month"], (await set.Content.ReadFromJsonAsync<HttpValidationProblemDetails>(ContractJson.Options, Ct))!.Errors.Keys);
    }

    [Theory]
    [InlineData("""{}""")]
    [InlineData("""{"shares":[null]}""")]
    [InlineData("""{"shares":[{"share":0.5}]}""")]
    [InlineData("""{"shares":[{"categoryId":"01a28ead-cfec-791f-89d9-4f5c61281fd9"}]}""")]
    public async Task Every_share_needs_its_category_and_value(string body)
    {
        using var content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");

        using var set = await _admin.Client.PutAsync(Uri("/api/allocations/2026-12"), content, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, set.StatusCode);
        Assert.Equal(["shares"], (await set.Content.ReadFromJsonAsync<HttpValidationProblemDetails>(ContractJson.Options, Ct))!.Errors.Keys);
    }

    [Fact]
    public async Task A_category_that_isnt_there_is_a_conflict_at_shares()
    {
        using var set = await _admin.Client.PutAsJsonAsync(Uri("/api/allocations/2026-12"),
            new AllocationMonthRequest([new(Guid.CreateVersion7(), 1m)]), ContractJson.Options, Ct);

        Assert.Equal(HttpStatusCode.Conflict, set.StatusCode);
        Assert.Equal(["shares"], (await set.Content.ReadFromJsonAsync<HttpValidationProblemDetails>(ContractJson.Options, Ct))!.Errors.Keys);
        Assert.Empty(_audit.Entries); // only a save is logged
    }

    private async Task<Guid> CategoryAsync(string name)
    {
        using var response = await _admin.Client.PostAsJsonAsync(Uri("/api/categories"), new CategoryRequest(name, 0m), ContractJson.Options, Ct);
        return (await response.Content.ReadFromJsonAsync<CategoryResponse>(ContractJson.Options, Ct))!.Id;
    }

    private async Task IncomeAsync(DateOnly received, decimal amount)
    {
        using var response = await _member.Client.PostAsJsonAsync(Uri("/api/income"),
            new IncomeEntryRequest(Guid.CreateVersion7(), null, Domain.Budgeting.IncomeKind.Salary, received, amount, null), ContractJson.Options, Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    private static Uri Uri(string path) => new(path, UriKind.Relative);
}
