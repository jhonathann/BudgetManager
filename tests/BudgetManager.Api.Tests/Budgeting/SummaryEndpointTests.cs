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

/// <summary>«Resumen»'s year view over HTTP (D34, #153). The rules are tested on the service; names and amounts are made up (D12).</summary>
public sealed class SummaryEndpointTests(PostgresFixture postgres) : IAsyncLifetime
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
    public async Task Everyone_reads_a_years_income_targets_and_spending_month_by_month()
    {
        var food = await PostAsync<CategoryResponse>(_admin, "/api/categories", new CategoryRequest("Comida", 0m));
        var concept = await PostAsync<ConceptResponse>(_admin, $"/api/categories/{food.Id}/concepts", new AddTreeItemRequest("Mercado"));
        var rubro = await PostAsync<RubroResponse>(_admin, $"/api/concepts/{concept.Id}/rubros", new AddTreeItemRequest("Supermercado"));
        using var set = await _admin.Client.PutAsJsonAsync(Uri("/api/allocations/2026-11"),
            new AllocationMonthRequest([new(food.Id, 0.5m)]), ContractJson.Options, Ct);
        await PostAsync<IncomeEntryResponse>(_member, "/api/income", new IncomeEntryRequest(Guid.CreateVersion7(), null, Domain.Budgeting.IncomeKind.Salary, new(2026, 12, 15), 4_000_000m, null));
        await PostAsync<MovementResponse>(_member, "/api/movements", new MovementRequest(Guid.CreateVersion7(), rubro.Id, new(2026, 12, 16), 450_000m, null, null));

        var year = await _member.Client.GetFromJsonAsync<YearSummaryResponse>(Uri("/api/summary/2026"), ContractJson.Options, Ct);

        Assert.Equal((2026, (DateOnly?)new DateOnly(2026, 11, 1), 4_000_000m), (year!.Year, year.BudgetStartsOn, year.Income[11]));
        var category = Assert.Single(year.Categories);
        Assert.Equal(("Comida", 2_000_000m, 450_000m), (category.Name, category.Targets[11], category.Spent[11]));
        Assert.Equal((0m, 0m, 1_550_000m), (category.Remaining[9], category.Remaining[10], category.Remaining[11])); // none before the start; what was left, carried on
        Assert.Equal([("Mercado", "Supermercado", 450_000m)], category.Concepts.SelectMany(c => c.Rubros.Select(r => (c.Name, r.Name, r.Spent[11]))));
    }

    [Theory]
    [InlineData("26")]
    [InlineData("02026")] // 2026 with a leading zero: not the address's form
    [InlineData("1999")]
    [InlineData("9999")]
    [InlineData("2026-12")]
    [InlineData("２０２６")] // full-width digits: not a year in the address's form
    public async Task A_year_must_be_given_as_four_digits(string year)
    {
        using var read = await _member.Client.GetAsync(Uri($"/api/summary/{System.Uri.EscapeDataString(year)}"), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, read.StatusCode);
        Assert.Equal(["year"], (await read.Content.ReadFromJsonAsync<HttpValidationProblemDetails>(ContractJson.Options, Ct))!.Errors.Keys);
    }

    [Fact]
    public async Task The_years_from_2000_to_a_year_from_now_are_read()
    {
        using var first = await _member.Client.GetAsync(Uri("/api/summary/2000"), Ct);
        using var next = await _member.Client.GetAsync(Uri($"/api/summary/{DateTime.UtcNow.Year + 1}"), Ct);

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK), (first.StatusCode, next.StatusCode));
    }

    private static async Task<T> PostAsync<T>(AuthTestData.SignedIn who, string path, object body)
    {
        using var response = await who.Client.PostAsJsonAsync(Uri(path), body, ContractJson.Options, Ct);
        Assert.True(response.IsSuccessStatusCode, $"{path}: {response.StatusCode}");
        return (await response.Content.ReadFromJsonAsync<T>(ContractJson.Options, Ct))!;
    }

    private static Uri Uri(string path) => new(path, UriKind.Relative);
}
