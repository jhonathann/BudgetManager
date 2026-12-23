using System.Net;
using System.Net.Http.Json;
using BudgetManager.Api.Movements;
using BudgetManager.Api.Tests.Auth;
using BudgetManager.Contracts;
using BudgetManager.Contracts.Categories;
using BudgetManager.Contracts.Movements;
using BudgetManager.Domain.Members;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace BudgetManager.Api.Tests.Movements;

/// <summary>Movements over HTTP (#24). The rules are tested on the service; names and amounts are made up (D12).</summary>
public sealed class MovementEndpointTests(PostgresFixture postgres) : IAsyncLifetime
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly CapturingLogger<MovementAudit> _audit = new();
    private ApiFactory _api = null!;
    private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> _factory = null!;
    private AuthTestData.SignedIn _admin = null!;
    private AuthTestData.SignedIn _member = null!;
    private Guid _rubro;

    public async ValueTask InitializeAsync()
    {
        // Its own database: a month's total counts every movement in it.
        var database = await postgres.CreateDatabaseAsync();
        _api = new ApiFactory(database);
        _factory = _api.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddSingleton<ILogger<MovementAudit>>(_audit)));
        _admin = await AuthTestData.SignedInAsync(postgres, _factory, MemberRole.Admin, Ct, database);
        _member = await AuthTestData.SignedInAsync(postgres, _factory, MemberRole.Member, Ct, database);
        var category = await CreatedAsync<CategoryResponse>("/api/categories", new CategoryRequest("Comida", 0m));
        var concept = await CreatedAsync<ConceptResponse>($"/api/categories/{category.Id}/concepts", new AddTreeItemRequest("Mercado"));
        _rubro = (await CreatedAsync<RubroResponse>($"/api/concepts/{concept.Id}/rubros", new AddTreeItemRequest("Frutas"))).Id;
    }

    public async ValueTask DisposeAsync()
    {
        _admin.Dispose();
        _member.Dispose();
        await _factory.DisposeAsync();
        await _api.DisposeAsync();
    }

    [Fact]
    public async Task Any_member_logs_edits_reads_and_deletes_movements()
    {
        var newMovement = new MovementRequest(Guid.CreateVersion7(), _rubro, new DateOnly(2026, 12, 15), 85_000m, "Plaza", null);
        using var added = await _member.Client.PostAsJsonAsync(Uri("/api/movements"), newMovement, ContractJson.Options, Ct);
        using var retried = await _member.Client.PostAsJsonAsync(Uri("/api/movements"), newMovement, ContractJson.Options, Ct); // the answer was lost
        var movement = (await added.Content.ReadFromJsonAsync<MovementResponse>(ContractJson.Options, Ct))!;
        using var edited = await _member.Client.PutAsJsonAsync(Uri($"/api/movements/{movement.Id}"),
            new MovementRequest(null, _rubro, new DateOnly(2026, 12, 20), -5_000m, null, "Devolución"), ContractJson.Options, Ct);
        var december = await _member.Client.GetFromJsonAsync<MovementMonthResponse>(Uri("/api/movements?month=2026-12"), ContractJson.Options, Ct);
        using var deleted = await _member.Client.DeleteAsync(Uri($"/api/movements/{movement.Id}"), Ct);
        using var again = await _member.Client.DeleteAsync(Uri($"/api/movements/{movement.Id}"), Ct);

        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.OK), (added.StatusCode, retried.StatusCode)); // saved once
        Assert.Equal(movement, await retried.Content.ReadFromJsonAsync<MovementResponse>(ContractJson.Options, Ct));
        Assert.Equal((HttpStatusCode.NoContent, HttpStatusCode.NoContent, HttpStatusCode.NotFound), (edited.StatusCode, deleted.StatusCode, again.StatusCode));
        Assert.Equal(
            [
                $"Member {_member.MemberId} (device {_member.DeviceId}) added movement {movement.Id}.", // once: the retry saved nothing new
                $"Member {_member.MemberId} (device {_member.DeviceId}) edited movement {movement.Id}.",
                $"Member {_member.MemberId} (device {_member.DeviceId}) deleted movement {movement.Id}.",
            ],
            _audit.Entries.Select(e => e.Message)); // a delete that found nothing isn't logged
        Assert.Equal(_member.MemberId, movement.CreatedBy); // who logged it
        Assert.Equal((new DateOnly(2026, 12, 1), -5_000m), (december!.Month, december.Total));
        Assert.Equal(("Devolución", (string?)null), (december.Movements.Single().Note, december.Movements.Single().Merchant));
        Assert.NotNull(december.Movements.Single().UpdatedAt);
    }

    [Fact]
    public async Task Recientes_are_the_signed_in_member_s_own()
    {
        using var logged = await _member.Client.PostAsJsonAsync(Uri("/api/movements"),
            new MovementRequest(Guid.CreateVersion7(), _rubro, new DateOnly(2026, 11, 3), 10_000m, null, null), ContractJson.Options, Ct);

        var mine = await _member.Client.GetFromJsonAsync<MovementMonthResponse>(Uri("/api/movements?month=2026-12"), ContractJson.Options, Ct);
        var theirs = await _admin.Client.GetFromJsonAsync<MovementMonthResponse>(Uri("/api/movements?month=2026-12"), ContractJson.Options, Ct);

        Assert.Equal(HttpStatusCode.Created, logged.StatusCode);
        Assert.Equal([_rubro], mine!.RecentRubros); // logged in another month: still a recent one
        Assert.Empty(theirs!.RecentRubros); // the admin logged nothing
    }

    [Theory]
    [InlineData(null)]
    [InlineData("2026-13")]
    [InlineData("9999-12")]
    [InlineData("1999-12")]
    public async Task A_month_must_be_given_as_year_and_month(string? month)
    {
        using var response = await _member.Client.GetAsync(Uri(month is null ? "/api/movements" : $"/api/movements?month={month}"), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["month"], (await response.Content.ReadFromJsonAsync<HttpValidationProblemDetails>(ContractJson.Options, Ct))!.Errors.Keys);
    }

    [Theory]
    [InlineData("POST", "amount,id,occurredOn,rubroId")] // a new movement also needs its id
    [InlineData("PUT", "amount,occurredOn,rubroId")]
    public async Task Every_missing_required_field_is_named_at_once(string method, string fields)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), Uri(method == "POST" ? "/api/movements" : $"/api/movements/{Guid.CreateVersion7()}"))
        {
            Content = new StringContent("""{"note":"Mercado"}""", System.Text.Encoding.UTF8, "application/json"),
        };

        using var response = await _member.Client.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(fields.Split(','), (await response.Content.ReadFromJsonAsync<HttpValidationProblemDetails>(ContractJson.Options, Ct))!.Errors.Keys.Order());
    }

    [Fact]
    public async Task Refusals_are_problems_at_their_field()
    {
        var id = Guid.CreateVersion7();
        using var zero = await _member.Client.PostAsJsonAsync(Uri("/api/movements"), new MovementRequest(id, _rubro, new DateOnly(2026, 12, 15), 0m, null, null), ContractJson.Options, Ct);
        using var unknownRubro = await _member.Client.PostAsJsonAsync(Uri("/api/movements"), new MovementRequest(id, Guid.CreateVersion7(), new DateOnly(2026, 12, 15), 100m, null, null), ContractJson.Options, Ct);
        using var first = await _member.Client.PostAsJsonAsync(Uri("/api/movements"), new MovementRequest(id, _rubro, new DateOnly(2026, 12, 15), 100m, null, null), ContractJson.Options, Ct);
        using var changed = await _member.Client.PostAsJsonAsync(Uri("/api/movements"), new MovementRequest(id, _rubro, new DateOnly(2026, 12, 15), 200m, null, null), ContractJson.Options, Ct);

        Assert.Equal((HttpStatusCode.BadRequest, HttpStatusCode.Conflict, HttpStatusCode.Created, HttpStatusCode.Conflict), (zero.StatusCode, unknownRubro.StatusCode, first.StatusCode, changed.StatusCode));
        Assert.Equal(["amount"], await FieldsAsync(zero));
        Assert.Equal(["rubroId"], await FieldsAsync(unknownRubro));
        Assert.Equal(["id"], await FieldsAsync(changed));
    }

    [Fact]
    public async Task The_same_movement_sent_twice_at_once_is_saved_once()
    {
        var newMovement = new MovementRequest(Guid.CreateVersion7(), _rubro, new DateOnly(2026, 11, 30), 85_000m, null, null);

        var answers = await Task.WhenAll(
            _member.Client.PostAsJsonAsync(Uri("/api/movements"), newMovement, ContractJson.Options, Ct),
            _member.Client.PostAsJsonAsync(Uri("/api/movements"), newMovement, ContractJson.Options, Ct));
        var november = await _member.Client.GetFromJsonAsync<MovementMonthResponse>(Uri("/api/movements?month=2026-11"), ContractJson.Options, Ct);

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Created], answers.Select(a => a.StatusCode).Order());
        Assert.Equal(85_000m, november!.Total);
        Assert.Single(_audit.Entries); // added once
        foreach (var answer in answers)
        {
            answer.Dispose();
        }
    }

    private async Task<T> CreatedAsync<T>(string path, object body)
    {
        using var response = await _admin.Client.PostAsJsonAsync(Uri(path), body, ContractJson.Options, Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<T>(ContractJson.Options, Ct))!;
    }

    private static async Task<IEnumerable<string>> FieldsAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<HttpValidationProblemDetails>(ContractJson.Options, Ct))!.Errors.Keys;

    private static Uri Uri(string path) => new(path, UriKind.Relative);
}
