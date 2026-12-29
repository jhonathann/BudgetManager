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
    private string _database = null!;
    private ApiFactory _api = null!;
    private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> _factory = null!;
    private AuthTestData.SignedIn _admin = null!;
    private AuthTestData.SignedIn _member = null!;

    public async ValueTask InitializeAsync()
    {
        _database = await postgres.CreateDatabaseAsync();
        _api = new ApiFactory(_database);
        _factory = _api.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddSingleton<ILogger<AdminAudit>>(_audit)));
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
            page.Entries.Select(e => (e.RecordedOn, e.ValueAfter, e.CreatedBy)));
    }

    [Theory]
    [InlineData("GET", "/api/wealth")]
    [InlineData("GET", "/api/wealth/accounts/0195f3a2-0000-7000-8000-000000000001")]
    [InlineData("POST", "/api/wealth/accounts")]
    [InlineData("PUT", "/api/wealth/accounts/0195f3a2-0000-7000-8000-000000000001")]
    [InlineData("POST", "/api/wealth/accounts/0195f3a2-0000-7000-8000-000000000001/archive")]
    [InlineData("POST", "/api/wealth/accounts/0195f3a2-0000-7000-8000-000000000001/restore")]
    public async Task Only_a_signed_in_device_reaches_the_family_s_wealth(string method, string path)
    {
        using var anonymous = _factory.CreateClient();

        using var response = await SendAsync(anonymous, new HttpMethod(method), path, method == "GET" ? null : new AccountRequest("Fondo", AccountKind.Investment));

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
