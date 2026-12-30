using System.Net;
using System.Net.Http.Json;
using BudgetManager.Api.Auth;
using BudgetManager.Api.Tests.Auth;
using BudgetManager.Contracts;
using BudgetManager.Contracts.Wealth;
using BudgetManager.Domain.Accounts;
using BudgetManager.Domain.Members;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace BudgetManager.Api.Tests.Wealth;

/// <summary>«Patrimonio» over HTTP (D35, #178). The rules are tested on the service; names and amounts are made up (D12).</summary>
public sealed class WealthEndpointTests(PostgresFixture postgres) : IAsyncLifetime
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly CapturingLogger<AdminAudit> _audit = new();
    private readonly CapturingLogger<Api.Wealth.AccountEntryAudit> _records = new();
    private readonly CapturingLogger<Api.Wealth.SplitAudit> _splits = new();
    private string _database = null!;
    private ApiFactory _api = null!;
    private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> _factory = null!;
    private AuthTestData.SignedIn _admin = null!;
    private AuthTestData.SignedIn _member = null!;

    public async ValueTask InitializeAsync()
    {
        _database = await postgres.CreateDatabaseAsync();
        _api = new ApiFactory(_database);
        _factory = _api.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddSingleton<ILogger<AdminAudit>>(_audit).AddSingleton<ILogger<Api.Wealth.AccountEntryAudit>>(_records).AddSingleton<ILogger<Api.Wealth.SplitAudit>>(_splits)));
        _admin = await AuthTestData.SignedInAsync(postgres, _factory, MemberRole.Admin, Ct, _database);
        _member = await AuthTestData.SignedInAsync(postgres, _factory, MemberRole.Member, Ct, _database);
    }

    public async ValueTask DisposeAsync()
    {
        _admin.Dispose();
        _member.Dispose();
        await _factory.DisposeAsync();
        await _api.DisposeAsync();
    }

    [Fact]
    public async Task Everyone_reads_every_account_its_figures_and_net_worth()
    {
        var fund = await SavedAccountAsync("Fondo", AccountKind.Investment, followed: true, (new(2026, 1, 1), 0m, 1_000m), (new(2026, 3, 1), 1_030m, 0m));
        await SavedAccountAsync("Préstamo", AccountKind.Debt, followed: false, (new(2026, 3, 1), 400m, 0m));

        var wealth = await _member.Client.GetFromJsonAsync<WealthResponse>(Uri("/api/wealth"), ContractJson.Options, Ct);

        Assert.Equal(1_030m - 400m, wealth!.NetWorth);
        Assert.Equal([("Fondo", AccountKind.Investment, 1_030m, true), ("Préstamo", AccountKind.Debt, 400m, false)],
            wealth.Accounts.Select(a => (a.Name, a.Kind, a.Value, a.Returns is not null)));
        Assert.Equal((1_000m, 1_030m, 30m), (wealth.Followed.PutIn, wealth.Followed.Value, wealth.Followed.Gain));
        Assert.Equal([("Fondora", fund, 1_030m)], wealth.FollowedGroups.Select(g => (g.Institution, Assert.Single(g.AccountIds), g.Returns.Value)));

        var page = await _member.Client.GetFromJsonAsync<AccountDetailResponse>(Uri($"/api/wealth/accounts/{fund}"), ContractJson.Options, Ct);

        Assert.Equal("Fondo", page!.Account.Name);
        Assert.Equal([(new DateOnly(2026, 1, 1), 1_000m, _member.MemberId), (new DateOnly(2026, 3, 1), 1_030m, _member.MemberId)],
            page.Entries.Select(e => (e.Entry.RecordedOn, e.Entry.ValueAfter, e.Entry.CreatedBy)));
    }

    [Theory]
    [InlineData("GET", "/api/wealth")]
    [InlineData("GET", "/api/wealth/accounts/0195f3a2-0000-7000-8000-000000000001")]
    [InlineData("POST", "/api/wealth/accounts")]
    [InlineData("PUT", "/api/wealth/accounts/0195f3a2-0000-7000-8000-000000000001")]
    [InlineData("POST", "/api/wealth/accounts/0195f3a2-0000-7000-8000-000000000001/archive")]
    [InlineData("POST", "/api/wealth/accounts/0195f3a2-0000-7000-8000-000000000001/restore")]
    [InlineData("POST", "/api/wealth/entries")]
    [InlineData("PUT", "/api/wealth/entries/0195f3a2-0000-7000-8000-000000000001")]
    [InlineData("DELETE", "/api/wealth/entries/0195f3a2-0000-7000-8000-000000000001")]
    [InlineData("PUT", "/api/wealth/entries")]
    [InlineData("GET", "/api/wealth/splits/2026-11")]
    [InlineData("POST", "/api/wealth/splits/2026-11")]
    public async Task Only_a_signed_in_device_reaches_the_family_s_wealth(string method, string path)
    {
        using var anonymous = _factory.CreateClient();

        using var response = await SendAsync(anonymous, new HttpMethod(method), path, method is "GET" or "DELETE" ? null : new { });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task An_account_that_isn_t_there_is_a_404()
    {
        using var unknown = await _member.Client.GetAsync(Uri($"/api/wealth/accounts/{Guid.CreateVersion7()}"), Ct);
        using var notAnId = await _member.Client.GetAsync(Uri("/api/wealth/accounts/fondo"), Ct);

        Assert.Equal((HttpStatusCode.NotFound, HttpStatusCode.NotFound), (unknown.StatusCode, notAnId.StatusCode));
        Assert.Equal("No such account.", (await unknown.Content.ReadFromJsonAsync<ProblemDetails>(ContractJson.Options, Ct))!.Title);
    }

    [Fact]
    public async Task An_admin_adds_edits_archives_and_restores_an_account()
    {
        using var added = await SendAsync(_admin.Client, HttpMethod.Post, "/api/wealth/accounts",
            new AccountRequest("Portafolio 1", AccountKind.Investment, "Fondora", _member.MemberId, FollowsReturn: true));
        var account = (await added.Content.ReadFromJsonAsync<AccountResponse>(ContractJson.Options, Ct))!;
        using var edited = await SendAsync(_admin.Client, HttpMethod.Put, $"/api/wealth/accounts/{account.Id}", new AccountRequest("Portafolio 2", AccountKind.Investment, "Fondora"));
        using var archived = await SendAsync(_admin.Client, HttpMethod.Post, $"/api/wealth/accounts/{account.Id}/archive", null);
        using var archivedAgain = await SendAsync(_admin.Client, HttpMethod.Post, $"/api/wealth/accounts/{account.Id}/archive", null);
        using var restored = await SendAsync(_admin.Client, HttpMethod.Post, $"/api/wealth/accounts/{account.Id}/restore", null);

        Assert.Equal(HttpStatusCode.Created, added.StatusCode);
        Assert.Equal(("Portafolio 1", "Fondora", (Guid?)_member.MemberId, true), (account.Name, account.Institution, account.OwnerMemberId, account.FollowsReturn));
        Assert.Equal([HttpStatusCode.NoContent, HttpStatusCode.NoContent, HttpStatusCode.NoContent, HttpStatusCode.NoContent],
            new[] { edited, archived, archivedAgain, restored }.Select(r => r.StatusCode));
        var wealth = await _member.Client.GetFromJsonAsync<WealthResponse>(Uri("/api/wealth"), ContractJson.Options, Ct);
        Assert.Equal(("Portafolio 2", (Guid?)null, false, false), (wealth!.Accounts[0].Name, wealth.Accounts[0].OwnerMemberId, wealth.Accounts[0].FollowsReturn, wealth.Accounts[0].Archived));

        // Editing, archiving and restoring are audited (once each: the repeat changed nothing); adding isn't.
        Assert.Equal([$"edited account {account.Id}.", $"archived account {account.Id}.", $"restored account {account.Id}."],
            _audit.Entries.Select(e => e.Message[(e.Message.IndexOf(") ", StringComparison.Ordinal) + 2)..]));
        Assert.All(_audit.Entries, e => Assert.StartsWith($"Admin {_admin.MemberId} (device {_admin.DeviceId})", e.Message, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("POST", "/api/wealth/accounts")]
    [InlineData("PUT", "/api/wealth/accounts/0195f3a2-0000-7000-8000-000000000001")]
    [InlineData("POST", "/api/wealth/accounts/0195f3a2-0000-7000-8000-000000000001/archive")]
    [InlineData("POST", "/api/wealth/accounts/0195f3a2-0000-7000-8000-000000000001/restore")]
    public async Task Only_admins_change_the_accounts(string method, string path)
    {
        using var response = await SendAsync(_member.Client, new HttpMethod(method), path, new AccountRequest("Fondo", AccountKind.Investment));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData("POST", "/api/wealth/accounts")]
    [InlineData("PUT", "/api/wealth/accounts/0195f3a2-0000-7000-8000-000000000001")]
    public async Task An_account_needs_its_kind(string method, string path)
    {
        using var response = await SendAsync(_admin.Client, new HttpMethod(method), path, new { name = "Fondo" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["kind"], (await response.Content.ReadFromJsonAsync<HttpValidationProblemDetails>(ContractJson.Options, Ct))!.Errors.Keys);
    }

    [Fact]
    public async Task A_name_taken_in_the_institution_is_a_409_under_the_name()
    {
        await SavedAccountAsync("Fondo", AccountKind.Investment, followed: false);

        using var response = await SendAsync(_admin.Client, HttpMethod.Post, "/api/wealth/accounts", new AccountRequest("FONDO", AccountKind.Savings, "fondora"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(["name"], (await response.Content.ReadFromJsonAsync<HttpValidationProblemDetails>(ContractJson.Options, Ct))!.Errors.Keys);
    }

    [Fact]
    public async Task A_member_adds_edits_and_deletes_records_and_saves_a_day_s_at_once()
    {
        var fund = await SavedAccountAsync("Fondo", AccountKind.Investment, followed: true);
        var cash = await SavedAccountAsync("Efectivo", AccountKind.Cash, followed: false);
        var id = Guid.CreateVersion7();
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-5)); // the family's date, as the API's
        var request = new AccountEntryRequest(id, fund, today.AddDays(-30), 1_000m, 500m);

        using var added = await SendAsync(_member.Client, HttpMethod.Post, "/api/wealth/entries", request);
        using var retried = await SendAsync(_member.Client, HttpMethod.Post, "/api/wealth/entries", request);
        using var edited = await SendAsync(_member.Client, HttpMethod.Put, $"/api/wealth/entries/{id}", new EditAccountEntryRequest(today.AddDays(-31), 1_000m, 400m));
        using var day = await SendAsync(_member.Client, HttpMethod.Put, "/api/wealth/entries",
            new AccountDayRequest(today, [new(fund, 1_450m, 0m), new(cash, 80_000m)]));
        var entry = (await added.Content.ReadFromJsonAsync<AccountEntryResponse>(ContractJson.Options, Ct))!;

        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.OK, HttpStatusCode.NoContent, HttpStatusCode.NoContent), (added.StatusCode, retried.StatusCode, edited.StatusCode, day.StatusCode));
        Assert.Equal((id, 1_500m, _member.MemberId), (entry.Id, entry.ValueAfter, entry.CreatedBy));
        var page = await _member.Client.GetFromJsonAsync<AccountDetailResponse>(Uri($"/api/wealth/accounts/{fund}"), ContractJson.Options, Ct);
        Assert.Equal([(today.AddDays(-31), 1_400m), (today, 1_450m)], page!.Entries.Select(e => (e.Entry.RecordedOn, e.Entry.ValueAfter)));

        using var deleted = await SendAsync(_member.Client, HttpMethod.Delete, $"/api/wealth/entries/{id}", null);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);

        // Each write is logged once (the retry saved nothing new), with ids only.
        Assert.Equal([$"added account record {id}.", $"edited account record {id}.", $"saved the records of {today:yyyy-MM-dd} for accounts {fund}, {cash}.", $"deleted account record {id}."],
            _records.Entries.Select(e => e.Message[(e.Message.IndexOf(") ", StringComparison.Ordinal) + 2)..]));
        Assert.All(_records.Entries, e => Assert.StartsWith($"Member {_member.MemberId} (device {_member.DeviceId})", e.Message, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("POST", "/api/wealth/entries", """{"contribution":null}""", "id accountId recordedOn valueBefore contribution")]
    [InlineData("PUT", "/api/wealth/entries/0195f3a2-0000-7000-8000-000000000001", "{}", "recordedOn valueBefore")]
    [InlineData("PUT", "/api/wealth/entries", "{}", "recordedOn accounts")]
    [InlineData("PUT", "/api/wealth/entries", """{"recordedOn":"2026-12-01","accounts":[{"valueBefore":1},null,{"accountId":"0195f3a2-0000-7000-8000-000000000001","valueBefore":1,"contribution":null}]}""",
        "accounts[0].accountId accounts[1] accounts[2].contribution")]
    public async Task A_record_s_required_fields_are_named_when_missing(string method, string path, string body, string fields)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), Uri(path)) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") };
        using var response = await _member.Client.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(fields.Split(' ').Order(), (await response.Content.ReadFromJsonAsync<HttpValidationProblemDetails>(ContractJson.Options, Ct))!.Errors.Keys.Order());
    }

    [Fact]
    public async Task A_savings_rubro_feeds_an_account_and_any_member_reads_what_the_budget_logged_there()
    {
        var fund = await SavedAccountAsync("Fondo", AccountKind.Investment, followed: true);
        using var category = await SendAsync(_admin.Client, HttpMethod.Post, "/api/categories", new Contracts.Categories.CategoryRequest("Ahorro", 0m, Kind: Domain.Categories.CategoryKind.Savings));
        var savings = (await category.Content.ReadFromJsonAsync<Contracts.Categories.CategoryResponse>(ContractJson.Options, Ct))!;
        using var concept = await SendAsync(_admin.Client, HttpMethod.Post, $"/api/categories/{savings.Id}/concepts", new Contracts.Categories.AddTreeItemRequest("Fondos"));
        var funds = (await concept.Content.ReadFromJsonAsync<Contracts.Categories.ConceptResponse>(ContractJson.Options, Ct))!;
        using var added = await SendAsync(_admin.Client, HttpMethod.Post, $"/api/concepts/{funds.Id}/rubros", new Contracts.Categories.AddTreeItemRequest("Aporte mensual"));
        var monthly = (await added.Content.ReadFromJsonAsync<Contracts.Categories.RubroResponse>(ContractJson.Options, Ct))!;

        using var linked = await SendAsync(_admin.Client, HttpMethod.Put, $"/api/rubros/{monthly.Id}", new Contracts.Categories.EditRubroRequest("Aporte mensual", funds.Id, fund));
        using var byMember = await SendAsync(_member.Client, HttpMethod.Put, $"/api/rubros/{monthly.Id}", new Contracts.Categories.EditRubroRequest("Aporte mensual", funds.Id, null));
        using var saved = await SendAsync(_member.Client, HttpMethod.Post, "/api/movements",
            new Contracts.Movements.MovementRequest(Guid.CreateVersion7(), monthly.Id, new DateOnly(2026, 11, 3), 700_000m, null, null));
        var november = await _member.Client.GetFromJsonAsync<List<LoggedContributionResponse>>(Uri("/api/wealth/logged-contributions?month=2026-11"), ContractJson.Options, Ct);
        using var badMonth = await _member.Client.GetAsync(Uri("/api/wealth/logged-contributions?month=noviembre"), Ct);

        var day = await _member.Client.GetFromJsonAsync<List<AccountDayRecordResponse>>(Uri($"/api/wealth/entries?on={DateOnly.FromDateTime(DateTime.UtcNow):yyyy-MM-dd}"), ContractJson.Options, Ct);
        using var badDay = await _member.Client.GetAsync(Uri("/api/wealth/entries?on=30/11/2026"), Ct);

        Assert.Equal((HttpStatusCode.NoContent, HttpStatusCode.Forbidden, HttpStatusCode.Created), (linked.StatusCode, byMember.StatusCode, saved.StatusCode));
        Assert.Empty(day!);
        Assert.Equal("on", (await badDay.Content.ReadFromJsonAsync<HttpValidationProblemDetails>(ContractJson.Options, Ct))!.Errors.Keys.Single());
        Assert.Equal([new LoggedContributionResponse(fund, 700_000m)], november);
        Assert.Equal(HttpStatusCode.BadRequest, badMonth.StatusCode);
        Assert.Equal("month", (await badMonth.Content.ReadFromJsonAsync<HttpValidationProblemDetails>(ContractJson.Options, Ct))!.Errors.Keys.Single());
    }

    [Fact]
    public async Task Any_member_calculates_a_month_s_split_and_everyone_reads_it()
    {
        var fund = await SavedAccountAsync("Fondo", AccountKind.Investment, followed: true, (new(2025, 11, 1), 0m, 1_000m), (new(2026, 11, 1), 1_100m, 0m));
        var request = new SplitCalculationRequest(Guid.CreateVersion7(), 500_000m);

        using var calculated = await SendAsync(_member.Client, HttpMethod.Post, "/api/wealth/splits/2026-11", request);
        using var again = await SendAsync(_member.Client, HttpMethod.Post, "/api/wealth/splits/2026-11", request);
        var month = await _admin.Client.GetFromJsonAsync<List<SplitCalculationResponse>>(Uri("/api/wealth/splits/2026-11"), ContractJson.Options, Ct);

        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.OK), (calculated.StatusCode, again.StatusCode));
        var kept = (await calculated.Content.ReadFromJsonAsync<SplitCalculationResponse>(ContractJson.Options, Ct))!;
        Assert.Equal((request.Id!.Value, _member.MemberId), (kept.Id, kept.CalculatedBy));
        Assert.Equal([new SplitPartResponse(fund, 500_000m, null)], kept.Parts);
        Assert.Equivalent(kept, await again.Content.ReadFromJsonAsync<SplitCalculationResponse>(ContractJson.Options, Ct), strict: true);
        Assert.Equivalent(kept, Assert.Single(month!), strict: true);
        Assert.Equal([$"Member {_member.MemberId} (device {_member.DeviceId}) calculated the savings split of 2026-11 ({kept.Id})."], _splits.Entries.Select(e => e.Message)); // once: the retry kept nothing new
    }

    [Fact]
    public async Task A_split_s_request_names_what_it_lacks_and_a_bad_month_is_refused()
    {
        using var empty = await SendAsync(_member.Client, HttpMethod.Post, "/api/wealth/splits/2026-11", new { });
        using var badMonth = await SendAsync(_member.Client, HttpMethod.Post, "/api/wealth/splits/noviembre", new SplitCalculationRequest(Guid.CreateVersion7(), 1m));
        using var badRead = await _member.Client.GetAsync(Uri("/api/wealth/splits/2026-13"), Ct);
        using var nobody = await SendAsync(_member.Client, HttpMethod.Post, "/api/wealth/splits/2026-11", new SplitCalculationRequest(Guid.CreateVersion7(), 1m));

        Assert.Equal(["amount", "id"], (await empty.Content.ReadFromJsonAsync<HttpValidationProblemDetails>(ContractJson.Options, Ct))!.Errors.Keys.Order());
        Assert.Equal("month", (await badMonth.Content.ReadFromJsonAsync<HttpValidationProblemDetails>(ContractJson.Options, Ct))!.Errors.Keys.Single());
        Assert.Equal("month", (await badRead.Content.ReadFromJsonAsync<HttpValidationProblemDetails>(ContractJson.Options, Ct))!.Errors.Keys.Single());
        Assert.Equal((HttpStatusCode.BadRequest, HttpStatusCode.BadRequest, HttpStatusCode.BadRequest, HttpStatusCode.Conflict), (empty.StatusCode, badMonth.StatusCode, badRead.StatusCode, nobody.StatusCode));
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string path, object? body)
    {
        using var request = new HttpRequestMessage(method, Uri(path))
        {
            Content = body is null ? null : JsonContent.Create(body, body.GetType(), options: ContractJson.Options),
        };
        return await client.SendAsync(request, Ct);
    }

    private async Task<Guid> SavedAccountAsync(string name, AccountKind kind, bool followed, params (DateOnly On, decimal ValueBefore, decimal Contribution)[] records)
    {
        await using var db = new BudgetDbContext(BudgetDatabase.CreateOptions(_database));
        var account = new Account { Name = name, Kind = kind, Institution = "Fondora", FollowsReturn = followed };
        db.Accounts.Add(account);
        db.AccountEntries.AddRange(records.Select(r => new AccountEntry
        {
            AccountId = account.Id,
            RecordedOn = r.On,
            ValueBefore = r.ValueBefore,
            Contribution = r.Contribution,
            CreatedBy = _member.MemberId,
        }));
        await db.SaveChangesAsync(Ct);
        return account.Id;
    }

    private static Uri Uri(string path) => new(path, UriKind.Relative);
}
