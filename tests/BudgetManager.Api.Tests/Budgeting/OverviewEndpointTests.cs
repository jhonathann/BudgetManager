using System.Net;
using System.Net.Http.Json;
using BudgetManager.Api.Tests.Auth;
using BudgetManager.Contracts;
using BudgetManager.Contracts.Budgeting;
using BudgetManager.Contracts.Categories;
using BudgetManager.Contracts.Movements;
using BudgetManager.Domain.Members;
using Microsoft.AspNetCore.Http;

namespace BudgetManager.Api.Tests.Budgeting;

/// <summary>The monthly view over HTTP (#26). The rules are tested on the service; names and amounts are made up (D12).</summary>
public sealed class OverviewEndpointTests(PostgresFixture postgres) : IAsyncLifetime
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ApiFactory _api = null!;
    private AuthTestData.SignedIn _admin = null!;
    private AuthTestData.SignedIn _member = null!;

    public async ValueTask InitializeAsync()
    {
        var database = await postgres.CreateDatabaseAsync();
        _api = new ApiFactory(database);
        _admin = await AuthTestData.SignedInAsync(postgres, _api, MemberRole.Admin, Ct, database);
        _member = await AuthTestData.SignedInAsync(postgres, _api, MemberRole.Member, Ct, database);
    }

    public async ValueTask DisposeAsync()
    {
        _admin.Dispose();
        _member.Dispose();
        await _api.DisposeAsync();
    }

    [Fact]
    public async Task Everyone_reads_a_months_targets_carry_over_and_spending()
    {
        var food = await PostAsync<CategoryResponse>(_admin, "/api/categories", new CategoryRequest("Comida", 100_000m));
        var concept = await PostAsync<ConceptResponse>(_admin, $"/api/categories/{food.Id}/concepts", new AddTreeItemRequest("Mercado"));
        var rubro = await PostAsync<RubroResponse>(_admin, $"/api/concepts/{concept.Id}/rubros", new AddTreeItemRequest("Supermercado"));
        using var set = await _admin.Client.PutAsJsonAsync(Uri("/api/allocations/2026-12"),
            new AllocationMonthRequest([new(food.Id, 0.5m)]), ContractJson.Options, Ct);
        await PostAsync<IncomeEntryResponse>(_member, "/api/income", new IncomeEntryRequest(Guid.CreateVersion7(), null, Domain.Budgeting.IncomeKind.Salary, new(2026, 12, 15), 4_000_000m, null));
        await PostAsync<MovementResponse>(_member, "/api/movements", new MovementRequest(Guid.CreateVersion7(), rubro.Id, new(2026, 12, 16), 450_000m, null, null));

        var december = await _member.Client.GetFromJsonAsync<MonthOverviewResponse>(Uri("/api/overview/2026-12"), ContractJson.Options, Ct);

        Assert.Equal((new DateOnly(2026, 12, 1), (DateOnly?)new DateOnly(2026, 12, 1), 4_000_000m), (december!.Month, december.BudgetStartsOn, december.Income));
        var category = Assert.Single(december.Categories);
        Assert.Equal(("Comida", 0.5m, 2_000_000m, 100_000m, 2_100_000m, 450_000m, 1_650_000m),
            (category.Name, category.Share, category.Target, category.CarryIn, category.Available, category.Spent, category.Remaining));
        Assert.Equal([("Mercado", 450_000m, "Supermercado", 450_000m)], category.Concepts.SelectMany(c => c.Rubros.Select(r => (c.Name, c.Spent, r.Name, r.Spent))));
    }

    [Theory]
    [InlineData("2026-13")]
    [InlineData("9999-12")]
    [InlineData("1999-12")]
    public async Task A_month_must_be_given_as_year_and_month(string month)
    {
        using var read = await _member.Client.GetAsync(Uri($"/api/overview/{month}"), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, read.StatusCode);
        Assert.Equal(["month"], (await read.Content.ReadFromJsonAsync<HttpValidationProblemDetails>(ContractJson.Options, Ct))!.Errors.Keys);
    }

    private static async Task<T> PostAsync<T>(AuthTestData.SignedIn who, string path, object body)
    {
        using var response = await who.Client.PostAsJsonAsync(Uri(path), body, ContractJson.Options, Ct);
        Assert.True(response.IsSuccessStatusCode, $"{path}: {response.StatusCode}");
        return (await response.Content.ReadFromJsonAsync<T>(ContractJson.Options, Ct))!;
    }

    private static Uri Uri(string path) => new(path, UriKind.Relative);
}
