using System.Net;
using System.Net.Http.Json;
using BudgetManager.Api.Auth;
using BudgetManager.Api.Tests.Auth;
using BudgetManager.Contracts;
using BudgetManager.Contracts.Categories;
using BudgetManager.Domain.Categories;
using BudgetManager.Domain.Members;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace BudgetManager.Api.Tests.Categories;

/// <summary>The tree over HTTP (D17, #20). The rules themselves are tested on the service; names are made up.</summary>
public sealed class CategoryEndpointTests(PostgresFixture postgres) : IAsyncLifetime
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly CapturingLogger<AdminAudit> _audit = new();
    private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> _factory = null!;
    private ApiFactory _api = null!;
    private AuthTestData.SignedIn _admin = null!;
    private AuthTestData.SignedIn _member = null!;

    public async ValueTask InitializeAsync()
    {
        // Each test gets its own database: the tree is one list for everyone.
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
    public async Task An_admin_builds_the_tree_and_everyone_reads_it()
    {
        var food = await CreatedAsync<CategoryResponse>("/api/categories", new CategoryRequest("Comida", 50_000m));
        var market = await CreatedAsync<ConceptResponse>($"/api/categories/{food.Id}/concepts", new AddTreeItemRequest("Mercado"));
        var fruit = await CreatedAsync<RubroResponse>($"/api/concepts/{market.Id}/rubros", new AddTreeItemRequest("Frutas"));

        var tree = await _member.Client.GetFromJsonAsync<List<CategoryResponse>>(Uri("/api/categories"), ContractJson.Options, Ct);

        var category = Assert.Single(tree!);
        Assert.Equal((food.Id, "Comida", 50_000m), (category.Id, category.Name, category.OpeningBalance));
        Assert.Equal((market.Id, food.Id, "Mercado"), (category.Concepts[0].Id, category.Concepts[0].CategoryId, category.Concepts[0].Name));
        Assert.Equal((fruit.Id, market.Id, "Frutas"), (category.Concepts[0].Rubros[0].Id, category.Concepts[0].Rubros[0].ConceptId, category.Concepts[0].Rubros[0].Name));
    }

    [Fact]
    public async Task Edits_orders_archives_and_restores_answer_no_content()
    {
        var food = await CreatedAsync<CategoryResponse>("/api/categories", new CategoryRequest("Comida", 0m));
        var home = await CreatedAsync<CategoryResponse>("/api/categories", new CategoryRequest("Hogar", 0m));
        var market = await CreatedAsync<ConceptResponse>($"/api/categories/{food.Id}/concepts", new AddTreeItemRequest("Mercado"));
        var fruit = await CreatedAsync<RubroResponse>($"/api/concepts/{market.Id}/rubros", new AddTreeItemRequest("Frutas"));

        (HttpMethod Method, string Path, object? Body)[] changes =
        [
            (HttpMethod.Put, $"/api/categories/{food.Id}", new CategoryRequest("Alimentación", 10_000m)),
            (HttpMethod.Put, $"/api/concepts/{market.Id}", new EditConceptRequest("Supermercado", home.Id)),
            (HttpMethod.Put, $"/api/rubros/{fruit.Id}", new EditRubroRequest("Frutas y verduras", market.Id, FedAccountId: null)),
            (HttpMethod.Put, "/api/categories/order", new TreeOrderRequest([home.Id, food.Id])),
            (HttpMethod.Put, $"/api/categories/{home.Id}/concepts/order", new TreeOrderRequest([market.Id])),
            (HttpMethod.Put, $"/api/concepts/{market.Id}/rubros/order", new TreeOrderRequest([fruit.Id])),
            (HttpMethod.Post, $"/api/rubros/{fruit.Id}/archive", null),
            (HttpMethod.Post, $"/api/rubros/{fruit.Id}/restore", null),
            (HttpMethod.Post, $"/api/concepts/{market.Id}/archive", null),
            (HttpMethod.Post, $"/api/concepts/{market.Id}/restore", null),
            (HttpMethod.Post, $"/api/categories/{food.Id}/archive", null),
        ];
        foreach (var (method, path, body) in changes)
        {
            using var response = await SendAsync(_admin.Client, method, path, body);
            Assert.True(response.StatusCode == HttpStatusCode.NoContent, $"{method} {path}: {response.StatusCode}");
        }

        var active = (await _member.Client.GetFromJsonAsync<List<CategoryResponse>>(Uri("/api/categories"), ContractJson.Options, Ct))!;
        var all = (await _member.Client.GetFromJsonAsync<List<CategoryResponse>>(Uri("/api/categories?includeArchived=true"), ContractJson.Options, Ct))!;
        Assert.Equal(["Hogar"], active.Select(c => c.Name));
        Assert.Equal(["Supermercado"], active[0].Concepts.Select(c => c.Name));
        Assert.Equal(["Frutas y verduras"], active[0].Concepts[0].Rubros.Select(r => r.Name));
        Assert.Equal(["Hogar", "Alimentación"], all.Select(c => c.Name));
        Assert.Equal(10_000m, all[1].OpeningBalance);
        Assert.NotNull(all[1].ArchivedAt);

        using var restored = await SendAsync(_admin.Client, HttpMethod.Post, $"/api/categories/{food.Id}/restore", null);
        using var restoredAgain = await SendAsync(_admin.Client, HttpMethod.Post, $"/api/categories/{food.Id}/restore", null);
        Assert.Equal((HttpStatusCode.NoContent, HttpStatusCode.NoContent), (restored.StatusCode, restoredAgain.StatusCode));

        // Archives, restores and the balance change are audited (once each: the repeat changed nothing); renames,
        // moves and reorders aren't.
        Assert.Equal(
            [
                $"changed the opening balance of category {food.Id}.",
                $"archived rubro {fruit.Id} and what was under it.", $"restored rubro {fruit.Id} and what was archived with it.",
                $"archived concept {market.Id} and what was under it.", $"restored concept {market.Id} and what was archived with it.",
                $"archived category {food.Id} and what was under it.", $"restored category {food.Id} and what was archived with it.",
            ],
            _audit.Entries.Select(e => e.Message[(e.Message.IndexOf(") ", StringComparison.Ordinal) + 2)..]));
        Assert.All(_audit.Entries, e => Assert.StartsWith($"Admin {_admin.MemberId} (device {_admin.DeviceId})", e.Message, StringComparison.Ordinal));
    }

    public static TheoryData<string, string> Changes => new()
    {
        { "POST", "/api/categories" },
        { "PUT", "/api/categories/order" },
        { "PUT", $"/api/categories/{Guid.Empty}" },
        { "POST", $"/api/categories/{Guid.Empty}/archive" },
        { "POST", $"/api/categories/{Guid.Empty}/restore" },
        { "POST", $"/api/categories/{Guid.Empty}/concepts" },
        { "PUT", $"/api/categories/{Guid.Empty}/concepts/order" },
        { "PUT", $"/api/concepts/{Guid.Empty}" },
        { "POST", $"/api/concepts/{Guid.Empty}/archive" },
        { "POST", $"/api/concepts/{Guid.Empty}/restore" },
        { "POST", $"/api/concepts/{Guid.Empty}/rubros" },
        { "PUT", $"/api/concepts/{Guid.Empty}/rubros/order" },
        { "PUT", $"/api/rubros/{Guid.Empty}" },
        { "POST", $"/api/rubros/{Guid.Empty}/archive" },
        { "POST", $"/api/rubros/{Guid.Empty}/restore" },
    };

    [Theory]
    [MemberData(nameof(Changes))]
    public async Task Only_admins_change_the_tree(string method, string path)
    {
        using var response = await SendAsync(_member.Client, new HttpMethod(method), path, new { });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData("POST", "/api/categories", """{"name":"Comida"}""", "openingBalance")]
    [InlineData("PUT", "/api/categories/{0}", """{"name":"Comida"}""", "openingBalance")]
    [InlineData("PUT", "/api/categories/order", "{}", "ids")]
    [InlineData("PUT", "/api/categories/{0}/concepts/order", "{}", "ids")]
    [InlineData("PUT", "/api/concepts/{0}", """{"name":"Mercado"}""", "categoryId")]
    [InlineData("PUT", "/api/concepts/{0}/rubros/order", "{}", "ids")]
    [InlineData("PUT", "/api/rubros/{0}", """{"name":"Frutas"}""", "conceptId")]
    public async Task A_request_without_a_required_field_is_refused_naming_it(string method, string path, string body, string field)
    {
        using var content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
        using var request = new HttpRequestMessage(new HttpMethod(method), Uri(string.Format(System.Globalization.CultureInfo.InvariantCulture, path, Guid.CreateVersion7()))) { Content = content };

        using var response = await _admin.Client.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(field, (await response.Content.ReadFromJsonAsync<HttpValidationProblemDetails>(ContractJson.Options, Ct))!.Errors.Keys);
    }

    [Fact]
    public async Task Moving_to_a_parent_that_isnt_there_is_a_conflict_at_the_parent_field()
    {
        var food = await CreatedAsync<CategoryResponse>("/api/categories", new CategoryRequest("Comida", 0m));
        var market = await CreatedAsync<ConceptResponse>($"/api/categories/{food.Id}/concepts", new AddTreeItemRequest("Mercado"));
        var fruit = await CreatedAsync<RubroResponse>($"/api/concepts/{market.Id}/rubros", new AddTreeItemRequest("Frutas"));

        using var concept = await SendAsync(_admin.Client, HttpMethod.Put, $"/api/concepts/{market.Id}", new EditConceptRequest("Mercado", Guid.CreateVersion7()));
        using var rubro = await SendAsync(_admin.Client, HttpMethod.Put, $"/api/rubros/{fruit.Id}", new EditRubroRequest("Frutas", Guid.CreateVersion7(), FedAccountId: null));

        Assert.Equal(HttpStatusCode.Conflict, concept.StatusCode);
        Assert.Equal(["categoryId"], (await concept.Content.ReadFromJsonAsync<HttpValidationProblemDetails>(ContractJson.Options, Ct))!.Errors.Keys);
        Assert.Equal(["conceptId"], (await rubro.Content.ReadFromJsonAsync<HttpValidationProblemDetails>(ContractJson.Options, Ct))!.Errors.Keys);
    }

    [Fact]
    public async Task Admins_read_the_accounts_a_rubro_can_feed()
    {
        var savings = await CreatedAsync<CategoryResponse>("/api/categories", new CategoryRequest("Ahorro", 0m, Kind: CategoryKind.Savings));
        var funds = await CreatedAsync<ConceptResponse>($"/api/categories/{savings.Id}/concepts", new AddTreeItemRequest("Fondos"));
        var monthly = await CreatedAsync<RubroResponse>($"/api/concepts/{funds.Id}/rubros", new AddTreeItemRequest("Aporte mensual"));

        var accounts = await _admin.Client.GetFromJsonAsync<RubroAccountsResponse>(Uri($"/api/rubros/{monthly.Id}/accounts"), ContractJson.Options, Ct);
        using var byMember = await _member.Client.GetAsync(Uri($"/api/rubros/{monthly.Id}/accounts"), Ct);
        using var unknown = await _admin.Client.GetAsync(Uri($"/api/rubros/{Guid.CreateVersion7()}/accounts"), Ct);

        Assert.Equal((null, 0), (accounts!.FedAccountId, accounts.Accounts.Count)); // no account yet, and it feeds none
        Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.NotFound), (byMember.StatusCode, unknown.StatusCode)); // the rubro's dialog is an admin's
    }

    [Fact]
    public async Task A_name_taken_is_a_conflict_on_the_name_field_and_an_unknown_item_is_not_found()
    {
        await CreatedAsync<CategoryResponse>("/api/categories", new CategoryRequest("Comida", 0m));

        using var taken = await _admin.Client.PostAsJsonAsync(Uri("/api/categories"), new CategoryRequest("comida", 0m), ContractJson.Options, Ct);
        using var unknown = await _admin.Client.PostAsync(Uri($"/api/concepts/{Guid.CreateVersion7()}/archive"), null, Ct);

        Assert.Equal(HttpStatusCode.Conflict, taken.StatusCode);
        Assert.Equal(["name"], (await taken.Content.ReadFromJsonAsync<HttpValidationProblemDetails>(ContractJson.Options, Ct))!.Errors.Keys);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    [Fact]
    public async Task A_category_s_colour_and_kind_are_set_and_kept_when_an_edit_leaves_them_out()
    {
        var food = await CreatedAsync<CategoryResponse>("/api/categories", new CategoryRequest("Comida", 0m)); // no colour: the first free; «Del mes»
        var savings = await CreatedAsync<CategoryResponse>("/api/categories", new CategoryRequest("Ahorros", 0m, "#a6ebae", CategoryKind.Savings));
        using var edited = await _admin.Client.PutAsJsonAsync(Uri($"/api/categories/{food.Id}"), new CategoryRequest("Comida", 0m, "#FF7FA8", CategoryKind.Fund), ContractJson.Options, Ct);
        // An app not yet updated sends the old savings flag and no kind: it is ignored, and the kind kept.
        using var older = await _admin.Client.PutAsJsonAsync(Uri($"/api/categories/{savings.Id}"), new { name = "Ahorro", openingBalance = 0m, isSavings = false }, ContractJson.Options, Ct);

        var tree = await _member.Client.GetFromJsonAsync<List<CategoryResponse>>(Uri("/api/categories"), ContractJson.Options, Ct);
        var raw = await _member.Client.GetStringAsync(Uri("/api/categories"), Ct);

        Assert.Equal(("#5BD46A", CategoryKind.Spending, "#A6EBAE", CategoryKind.Savings), (food.Color, food.Kind, savings.Color, savings.Kind));
        Assert.Equal((HttpStatusCode.NoContent, HttpStatusCode.NoContent), (edited.StatusCode, older.StatusCode));
        Assert.Equal([("Comida", "#FF7FA8", CategoryKind.Fund), ("Ahorro", "#A6EBAE", CategoryKind.Savings)], tree!.Select(c => (c.Name, c.Color, c.Kind)));
        Assert.Contains("\"kind\":\"fund\"", raw, StringComparison.Ordinal); // on the wire as in the database
    }

    [Fact]
    public async Task An_unknown_kind_is_refused()
    {
        using var response = await _admin.Client.PostAsJsonAsync(Uri("/api/categories"), new { name = "Comida", openingBalance = 0m, kind = "weekly" }, ContractJson.Options, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task A_colour_outside_the_palette_is_refused_on_the_color_field()
    {
        using var response = await _admin.Client.PostAsJsonAsync(Uri("/api/categories"), new CategoryRequest("Comida", 0m, "#123456"), ContractJson.Options, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["color"], (await response.Content.ReadFromJsonAsync<HttpValidationProblemDetails>(ContractJson.Options, Ct))!.Errors.Keys);
    }

    private async Task<T> CreatedAsync<T>(string path, object body)
    {
        using var response = await _admin.Client.PostAsJsonAsync(Uri(path), body, ContractJson.Options, Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<T>(ContractJson.Options, Ct))!;
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string path, object? body)
    {
        using var request = new HttpRequestMessage(method, Uri(path))
        {
            Content = body is null ? null : JsonContent.Create(body, body.GetType(), options: ContractJson.Options),
        };
        return await client.SendAsync(request, Ct);
    }

    private static Uri Uri(string path) => new(path, UriKind.Relative);
}
