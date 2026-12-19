using System.Net;
using System.Net.Http.Json;
using BudgetManager.Api.Tests.Auth;
using BudgetManager.Contracts;
using BudgetManager.Contracts.Auth;
using BudgetManager.Contracts.Budgeting;
using BudgetManager.Domain.Budgeting;
using BudgetManager.Domain.Members;
using Microsoft.AspNetCore.Http;

namespace BudgetManager.Api.Tests.Budgeting;

/// <summary>Income over HTTP (#22). The rules are tested on the service; amounts are made up (D12).</summary>
public sealed class IncomeEndpointTests(PostgresFixture postgres) : IAsyncLifetime
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ApiFactory _factory = null!;
    private AuthTestData.SignedIn _member = null!;

    public async ValueTask InitializeAsync()
    {
        // Its own database: a month's total counts every entry in it.
        var database = await postgres.CreateDatabaseAsync();
        _factory = new ApiFactory(database);
        _member = await AuthTestData.SignedInAsync(postgres, _factory, MemberRole.Member, Ct, database);
    }

    public async ValueTask DisposeAsync()
    {
        _member.Dispose();
        await _factory.DisposeAsync();
    }

    [Fact]
    public async Task Any_member_records_edits_reads_and_deletes_income()
    {
        using var added = await _member.Client.PostAsJsonAsync(Uri("/api/income"),
            new IncomeEntryRequest(_member.MemberId, IncomeKind.Salary, new DateOnly(2026, 12, 15), 4_500_000m, "Nómina"), ContractJson.Options, Ct);
        var entry = (await added.Content.ReadFromJsonAsync<IncomeEntryResponse>(ContractJson.Options, Ct))!;
        using var edited = await _member.Client.PutAsJsonAsync(Uri($"/api/income/{entry.Id}"),
            new IncomeEntryRequest(null, IncomeKind.Other, new DateOnly(2026, 12, 20), 100_000m, null), ContractJson.Options, Ct);
        var december = await _member.Client.GetFromJsonAsync<IncomeMonthResponse>(Uri("/api/income?month=2026-12"), ContractJson.Options, Ct);
        using var deleted = await _member.Client.DeleteAsync(Uri($"/api/income/{entry.Id}"), Ct);
        using var again = await _member.Client.DeleteAsync(Uri($"/api/income/{entry.Id}"), Ct);

        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.NoContent, HttpStatusCode.NoContent, HttpStatusCode.NotFound), (added.StatusCode, edited.StatusCode, deleted.StatusCode, again.StatusCode));
        Assert.Equal((_member.MemberId, _member.MemberId), (entry.MemberId, entry.CreatedBy)); // who recorded it
        Assert.Equal(("2026-12", 100_000m), (december!.Month, december.Total));
        Assert.Equal((null, IncomeKind.Other), (december.Entries.Single().MemberId, december.Entries.Single().Kind));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("2026-13")]
    [InlineData("diciembre")]
    [InlineData("2026-12-01")]
    public async Task A_month_must_be_given_as_year_and_month(string? month)
    {
        using var response = await _member.Client.GetAsync(Uri(month is null ? "/api/income" : $"/api/income?month={month}"), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["month"], (await response.Content.ReadFromJsonAsync<HttpValidationProblemDetails>(ContractJson.Options, Ct))!.Errors.Keys);
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    public async Task Every_missing_required_field_is_named_at_once(string method)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), Uri(method == "POST" ? "/api/income" : $"/api/income/{Guid.CreateVersion7()}"))
        {
            Content = new StringContent("""{"description":"Prima"}""", System.Text.Encoding.UTF8, "application/json"),
        };

        using var response = await _member.Client.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["amount", "kind", "receivedOn"], (await response.Content.ReadFromJsonAsync<HttpValidationProblemDetails>(ContractJson.Options, Ct))!.Errors.Keys.Order());
    }

    [Fact]
    public async Task A_refused_amount_is_a_problem_at_its_field()
    {
        using var response = await _member.Client.PostAsJsonAsync(Uri("/api/income"),
            new IncomeEntryRequest(null, IncomeKind.Other, new DateOnly(2026, 12, 15), 0m, null), ContractJson.Options, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["amount"], (await response.Content.ReadFromJsonAsync<HttpValidationProblemDetails>(ContractJson.Options, Ct))!.Errors.Keys);
    }

    [Fact]
    public async Task Every_member_reads_the_family_names()
    {
        var family = await _member.Client.GetFromJsonAsync<List<FamilyMemberResponse>>(Uri("/api/family"), ContractJson.Options, Ct);

        var me = Assert.Single(family!);
        Assert.Equal((_member.MemberId, _member.Name, true), (me.Id, me.DisplayName, me.Active));
    }

    private static Uri Uri(string path) => new(path, UriKind.Relative);
}
