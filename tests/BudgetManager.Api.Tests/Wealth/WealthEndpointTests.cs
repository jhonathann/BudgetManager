using System.Net;
using System.Net.Http.Json;
using BudgetManager.Api.Tests.Auth;
using BudgetManager.Contracts;
using BudgetManager.Contracts.Wealth;
using BudgetManager.Domain.Accounts;
using BudgetManager.Domain.Members;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;

namespace BudgetManager.Api.Tests.Wealth;

/// <summary>«Patrimonio» over HTTP (D35, #178). The rules are tested on the service; names and amounts are made up (D12).</summary>
public sealed class WealthEndpointTests(PostgresFixture postgres) : IAsyncLifetime
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string _database = null!;
    private ApiFactory _api = null!;
    private AuthTestData.SignedIn _member = null!;

    public async ValueTask InitializeAsync()
    {
        _database = await postgres.CreateDatabaseAsync();
        _api = new ApiFactory(_database);
        _member = await AuthTestData.SignedInAsync(postgres, _api, MemberRole.Member, Ct, _database);
    }

    public async ValueTask DisposeAsync()
    {
        _member.Dispose();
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
    [InlineData("/api/wealth")]
    [InlineData("/api/wealth/accounts/0195f3a2-0000-7000-8000-000000000001")]
    public async Task Only_a_signed_in_device_reads_the_family_s_wealth(string path)
    {
        using var anonymous = _api.CreateClient();

        using var read = await anonymous.GetAsync(Uri(path), Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, read.StatusCode);
    }

    [Fact]
    public async Task An_account_that_isn_t_there_is_a_404()
    {
        using var unknown = await _member.Client.GetAsync(Uri($"/api/wealth/accounts/{Guid.CreateVersion7()}"), Ct);
        using var notAnId = await _member.Client.GetAsync(Uri("/api/wealth/accounts/fondo"), Ct);

        Assert.Equal((HttpStatusCode.NotFound, HttpStatusCode.NotFound), (unknown.StatusCode, notAnId.StatusCode));
        Assert.Equal("No such account.", (await unknown.Content.ReadFromJsonAsync<ProblemDetails>(ContractJson.Options, Ct))!.Title);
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
