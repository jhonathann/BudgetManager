using System.Net;
using System.Net.Http.Json;
using BudgetManager.Api.Tests.Auth;
using BudgetManager.Contracts;
using BudgetManager.Contracts.Budgeting;
using BudgetManager.Domain.Budgeting;
using BudgetManager.Domain.Members;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace BudgetManager.Api.Tests.Budgeting;

/// <summary>Income over HTTP (#22). The rules are tested on the service; amounts are made up (D12).</summary>
public sealed class IncomeEndpointTests(PostgresFixture postgres) : IAsyncLifetime
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly CapturingLogger<BudgetManager.Api.Budgeting.IncomeAudit> _audit = new();
    private ApiFactory _api = null!;
    private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> _factory = null!;
    private AuthTestData.SignedIn _member = null!;

    public async ValueTask InitializeAsync()
    {
        // Its own database: a month's total counts every entry in it.
        var database = await postgres.CreateDatabaseAsync();
        _api = new ApiFactory(database);
        _factory = _api.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddSingleton<ILogger<BudgetManager.Api.Budgeting.IncomeAudit>>(_audit)));
        _member = await AuthTestData.SignedInAsync(postgres, _factory, MemberRole.Member, Ct, database);
    }

    public async ValueTask DisposeAsync()
    {
        _member.Dispose();
        await _factory.DisposeAsync();
        await _api.DisposeAsync();
    }

    [Fact]
    public async Task Any_member_records_edits_reads_and_deletes_income()
    {
        var newEntry = new IncomeEntryRequest(Guid.CreateVersion7(), _member.MemberId, IncomeKind.Salary, new DateOnly(2026, 12, 15), 4_500_000m, "Nómina");
        using var added = await _member.Client.PostAsJsonAsync(Uri("/api/income"), newEntry, ContractJson.Options, Ct);
        using var retried = await _member.Client.PostAsJsonAsync(Uri("/api/income"), newEntry, ContractJson.Options, Ct); // the answer was lost
        var entry = (await added.Content.ReadFromJsonAsync<IncomeEntryResponse>(ContractJson.Options, Ct))!;
        using var edited = await _member.Client.PutAsJsonAsync(Uri($"/api/income/{entry.Id}"),
            new IncomeEntryRequest(null, null, IncomeKind.Other, new DateOnly(2026, 12, 20), 100_000m, null), ContractJson.Options, Ct);
        var december = await _member.Client.GetFromJsonAsync<IncomeMonthResponse>(Uri("/api/income?month=2026-12"), ContractJson.Options, Ct);
        using var deleted = await _member.Client.DeleteAsync(Uri($"/api/income/{entry.Id}"), Ct);
        using var again = await _member.Client.DeleteAsync(Uri($"/api/income/{entry.Id}"), Ct);

        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.OK), (added.StatusCode, retried.StatusCode)); // saved once
        Assert.Equal(entry, await retried.Content.ReadFromJsonAsync<IncomeEntryResponse>(ContractJson.Options, Ct));
        Assert.Equal((HttpStatusCode.NoContent, HttpStatusCode.NoContent, HttpStatusCode.NotFound), (edited.StatusCode, deleted.StatusCode, again.StatusCode));
        Assert.Equal(
            [
                $"Member {_member.MemberId} (device {_member.DeviceId}) added income entry {entry.Id}.", // once: the retry saved nothing new
                $"Member {_member.MemberId} (device {_member.DeviceId}) edited income entry {entry.Id}.",
                $"Member {_member.MemberId} (device {_member.DeviceId}) deleted income entry {entry.Id}.",
            ],
            _audit.Entries.Select(e => e.Message)); // a delete that found nothing isn't logged
        Assert.Equal((_member.MemberId, _member.MemberId), (entry.MemberId, entry.CreatedBy)); // who recorded it
        Assert.Equal((new DateOnly(2026, 12, 1), 100_000m), (december!.Month, december.Total));
        Assert.Equal((null, IncomeKind.Other), (december.Entries.Single().MemberId, december.Entries.Single().Kind));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("2026-13")]
    [InlineData("diciembre")]
    [InlineData("2026-12-01")]
    [InlineData("9999-12")]   // no 500: outside the dates entries may have
    [InlineData("1999-12")]
    public async Task A_month_must_be_given_as_year_and_month(string? month)
    {
        using var response = await _member.Client.GetAsync(Uri(month is null ? "/api/income" : $"/api/income?month={month}"), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["month"], (await response.Content.ReadFromJsonAsync<HttpValidationProblemDetails>(ContractJson.Options, Ct))!.Errors.Keys);
    }

    [Theory]
    [InlineData("POST", "amount,id,kind,receivedOn")] // a new entry also needs its id
    [InlineData("PUT", "amount,kind,receivedOn")]
    public async Task Every_missing_required_field_is_named_at_once(string method, string fields)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), Uri(method == "POST" ? "/api/income" : $"/api/income/{Guid.CreateVersion7()}"))
        {
            Content = new StringContent("""{"description":"Prima"}""", System.Text.Encoding.UTF8, "application/json"),
        };

        using var response = await _member.Client.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(fields.Split(','), (await response.Content.ReadFromJsonAsync<HttpValidationProblemDetails>(ContractJson.Options, Ct))!.Errors.Keys.Order());
    }

    [Fact]
    public async Task A_refused_amount_is_a_problem_at_its_field()
    {
        using var response = await _member.Client.PostAsJsonAsync(Uri("/api/income"),
            new IncomeEntryRequest(Guid.CreateVersion7(), null, IncomeKind.Other, new DateOnly(2026, 12, 15), 0m, null), ContractJson.Options, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["amount"], (await response.Content.ReadFromJsonAsync<HttpValidationProblemDetails>(ContractJson.Options, Ct))!.Errors.Keys);
    }

    [Fact]
    public async Task An_id_already_saved_with_other_values_or_not_made_by_the_app_is_a_problem_at_the_id()
    {
        var id = Guid.CreateVersion7();
        using var first = await _member.Client.PostAsJsonAsync(Uri("/api/income"),
            new IncomeEntryRequest(id, null, IncomeKind.Other, new DateOnly(2026, 12, 15), 100m, null), ContractJson.Options, Ct);
        using var changed = await _member.Client.PostAsJsonAsync(Uri("/api/income"), // the amount was changed after the answer was lost
            new IncomeEntryRequest(id, null, IncomeKind.Other, new DateOnly(2026, 12, 15), 200m, null), ContractJson.Options, Ct);
        using var notV7 = await _member.Client.PostAsJsonAsync(Uri("/api/income"),
            new IncomeEntryRequest(Guid.NewGuid(), null, IncomeKind.Other, new DateOnly(2026, 12, 15), 100m, null), ContractJson.Options, Ct);

        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.Conflict, HttpStatusCode.BadRequest), (first.StatusCode, changed.StatusCode, notV7.StatusCode));
        Assert.Equal(["id"], (await changed.Content.ReadFromJsonAsync<HttpValidationProblemDetails>(ContractJson.Options, Ct))!.Errors.Keys);
        Assert.Equal(["id"], (await notV7.Content.ReadFromJsonAsync<HttpValidationProblemDetails>(ContractJson.Options, Ct))!.Errors.Keys);
    }

    [Fact]
    public async Task The_same_entry_sent_twice_at_once_is_saved_once()
    {
        var newEntry = new IncomeEntryRequest(Guid.CreateVersion7(), null, IncomeKind.Bonus, new DateOnly(2026, 11, 30), 850_000m, null);

        var answers = await Task.WhenAll(
            _member.Client.PostAsJsonAsync(Uri("/api/income"), newEntry, ContractJson.Options, Ct),
            _member.Client.PostAsJsonAsync(Uri("/api/income"), newEntry, ContractJson.Options, Ct));
        var november = await _member.Client.GetFromJsonAsync<IncomeMonthResponse>(Uri("/api/income?month=2026-11"), ContractJson.Options, Ct);

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Created], answers.Select(a => a.StatusCode).Order());
        Assert.Equal(850_000m, november!.Total);
        foreach (var answer in answers)
        {
            answer.Dispose();
        }
    }

    private static Uri Uri(string path) => new(path, UriKind.Relative);
}
