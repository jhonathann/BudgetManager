using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using BudgetManager.Api.Auth;
using BudgetManager.Contracts;
using BudgetManager.Contracts.Auth;
using BudgetManager.Domain.Members;
using BudgetManager.Infrastructure.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;

namespace BudgetManager.Api.Tests.Auth;

public class MemberEndpointTests(PostgresFixture postgres)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("GET", "/api/members")]
    [InlineData("POST", "/api/members")]
    [InlineData("POST", "/api/members/{member}/pairing-codes")]
    [InlineData("POST", "/api/members/{member}/deactivate")]
    [InlineData("POST", "/api/members/{member}/role")]
    [InlineData("POST", "/api/devices/{device}/revoke")]
    [InlineData("PUT", "/api/members/{member}/color")]
    public async Task Only_admins_manage_members(string method, string route)
    {
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var anonymous = factory.CreateClient();
        using var member = await SignedInAsync(factory, MemberRole.Member);
        var path = route.Replace("{member}", member.MemberId.ToString(), StringComparison.Ordinal)
                        .Replace("{device}", member.DeviceId.ToString(), StringComparison.Ordinal);

        using var noToken = await SendAsync(anonymous, method, path);
        using var notAdmin = await SendAsync(member.Client, method, path);

        Assert.Equal(HttpStatusCode.Unauthorized, noToken.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, notAdmin.StatusCode);
    }

    [Fact]
    public async Task An_admin_cannot_revoke_the_device_they_are_using()
    {
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var admin = await SignedInAsync(factory, MemberRole.Admin);

        using var response = await admin.Client.PostAsync(Uri($"/api/devices/{admin.DeviceId}/revoke"), null, Ct);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task An_admin_sees_members_with_their_devices()
    {
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var admin = await SignedInAsync(factory, MemberRole.Admin);

        var members = await admin.Client.GetFromJsonAsync<List<MemberResponse>>(Uri("/api/members"), ContractJson.Options, Ct);

        var me = Assert.Single(members!, m => m.Id == admin.MemberId);
        Assert.Equal(MemberRole.Admin, me.Role);
        var device = Assert.Single(me.Devices);
        Assert.Equal((admin.DeviceId, DevicePlatform.Android, (RevocationReason?)null), (device.Id, device.Platform, device.RevokedReason));
    }

    [Fact]
    public async Task Enums_travel_as_snake_case_strings()
    {
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var admin = await SignedInAsync(factory, MemberRole.Admin);
        using var member = await SignedInAsync(factory, MemberRole.Member);
        await using (var db = postgres.CreateContext())
        {
            await db.Devices.Where(d => d.Id == member.DeviceId).ExecuteUpdateAsync(
                set => set.SetProperty(d => d.RevokedAt, DateTimeOffset.UtcNow).SetProperty(d => d.RevokedReason, RevocationReason.TokenReuse), Ct);
        }

        var json = await admin.Client.GetStringAsync(Uri("/api/members"), Ct);

        Assert.Contains("\"role\":\"admin\"", json, StringComparison.Ordinal);
        Assert.Contains("\"platform\":\"android\"", json, StringComparison.Ordinal);
        Assert.Contains("\"revokedReason\":\"token_reuse\"", json, StringComparison.Ordinal); // several words: snake_case
    }

    [Fact]
    public async Task An_admin_adds_a_member_whose_code_pairs_a_device()
    {
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var admin = await SignedInAsync(factory, MemberRole.Admin);

        using var created = await admin.Client.PostAsJsonAsync(Uri("/api/members"), new AddMemberRequest($"New member {Guid.NewGuid():N}"), ContractJson.Options, Ct);
        var code = await created.Content.ReadFromJsonAsync<PairingCodeResponse>(ContractJson.Options, Ct);
        using var anonymous = factory.CreateClient();
        using var paired = await anonymous.PostAsJsonAsync(Uri("/api/pairing/redeem"), new RedeemPairingCodeRequest(code!.Code, "Phone", DevicePlatform.Android), ContractJson.Options, Ct);

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal("no-store", created.Headers.CacheControl?.ToString());
        Assert.Equal(HttpStatusCode.OK, paired.StatusCode);
        Assert.Equal(code.MemberId, (await paired.Content.ReadFromJsonAsync<RedeemPairingCodeResponse>(ContractJson.Options, Ct))!.MemberId);
        var members = await admin.Client.GetFromJsonAsync<List<MemberResponse>>(Uri("/api/members"), ContractJson.Options, Ct);
        Assert.Equal(admin.DeviceId, members!.Single(m => m.Id == code.MemberId).Devices.Single().PairedByDeviceId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public async Task Adding_a_member_needs_a_name(string? name)
    {
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var admin = await SignedInAsync(factory, MemberRole.Admin);

        using var response = await admin.Client.PostAsJsonAsync(Uri("/api/members"), new AddMemberRequest(name), ContractJson.Options, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("displayName", (await response.Content.ReadFromJsonAsync<ValidationProblemDetails>(ContractJson.Options, Ct))!.Errors.Keys);
    }

    [Fact]
    public async Task Adding_a_member_with_a_taken_name_is_a_conflict()
    {
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var admin = await SignedInAsync(factory, MemberRole.Admin);

        using var response = await admin.Client.PostAsJsonAsync(Uri("/api/members"), new AddMemberRequest(admin.Name), ContractJson.Options, Ct);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task An_admin_issues_another_code_for_a_member()
    {
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var admin = await SignedInAsync(factory, MemberRole.Admin);
        using var member = await SignedInAsync(factory, MemberRole.Member);

        using var issued = await admin.Client.PostAsync(Uri($"/api/members/{member.MemberId}/pairing-codes"), null, Ct);
        using var unknown = await admin.Client.PostAsync(Uri($"/api/members/{Guid.CreateVersion7()}/pairing-codes"), null, Ct);

        Assert.Equal(HttpStatusCode.OK, issued.StatusCode);
        Assert.Equal("no-store", issued.Headers.CacheControl?.ToString()); // a pairing code is a secret
        Assert.Equal(member.MemberId, (await issued.Content.ReadFromJsonAsync<PairingCodeResponse>(ContractJson.Options, Ct))!.MemberId);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    [Fact]
    public async Task Revoking_a_device_locks_it_out_immediately()
    {
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var admin = await SignedInAsync(factory, MemberRole.Admin);
        using var member = await SignedInAsync(factory, MemberRole.Member);
        using var before = await member.Client.GetAsync(Uri("/api/me/devices"), Ct);

        using var revoke = await admin.Client.PostAsync(Uri($"/api/devices/{member.DeviceId}/revoke"), null, Ct);
        using var after = await member.Client.GetAsync(Uri("/api/me/devices"), Ct);
        using var unknown = await admin.Client.PostAsync(Uri($"/api/devices/{Guid.CreateVersion7()}/revoke"), null, Ct);

        Assert.Equal(HttpStatusCode.OK, before.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, revoke.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, after.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        var members = await admin.Client.GetFromJsonAsync<List<MemberResponse>>(Uri("/api/members"), ContractJson.Options, Ct);
        var revoked = Assert.Single(members!.Single(m => m.Id == member.MemberId).Devices);
        Assert.Equal(RevocationReason.Admin, revoked.RevokedReason); // the Devices view can say why
        Assert.NotNull(revoked.RevokedAt);
    }

    [Fact]
    public async Task Deactivating_a_member_locks_out_their_devices()
    {
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var admin = await SignedInAsync(factory, MemberRole.Admin);
        using var member = await SignedInAsync(factory, MemberRole.Member);

        using var deactivate = await admin.Client.PostAsync(Uri($"/api/members/{member.MemberId}/deactivate"), null, Ct);
        using var after = await member.Client.GetAsync(Uri("/api/me/devices"), Ct);
        using var self = await admin.Client.PostAsync(Uri($"/api/members/{admin.MemberId}/deactivate"), null, Ct);
        using var unknown = await admin.Client.PostAsync(Uri($"/api/members/{Guid.CreateVersion7()}/deactivate"), null, Ct);

        Assert.Equal(HttpStatusCode.NoContent, deactivate.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, after.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, self.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    [Fact]
    public async Task A_role_change_takes_effect_on_the_next_request_both_ways()
    {
        var audit = new CapturingLogger<AdminAudit>();
        await using var api = new ApiFactory(postgres.ConnectionString);
        await using var factory = api.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddSingleton<ILogger<AdminAudit>>(audit)));
        using var ana = await SignedInAsync(factory, MemberRole.Admin);
        using var bea = await SignedInAsync(factory, MemberRole.Admin);
        using var luis = await SignedInAsync(factory, MemberRole.Member);

        using var promoted = await ChangeRoleAsync(ana.Client, luis.MemberId, MemberRole.Admin);
        using var luisOldToken = await luis.Client.GetAsync(Uri("/api/me/devices"), Ct);
        using var demoted = await ChangeRoleAsync(ana.Client, bea.MemberId, MemberRole.Member);
        using var beaOldToken = await bea.Client.GetAsync(Uri("/api/members"), Ct);
        using var beaAsMember = factory.CreateClient();
        beaAsMember.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(bea.DeviceId, bea.MemberId, MemberRole.Member));
        using var beaSignedInAgain = await beaAsMember.GetAsync(Uri("/api/members"), Ct);
        using var unchanged = await ChangeRoleAsync(ana.Client, luis.MemberId, MemberRole.Admin); // already: 204, nothing logged

        Assert.Equal([HttpStatusCode.NoContent, HttpStatusCode.NoContent, HttpStatusCode.NoContent], new[] { promoted, demoted, unchanged }.Select(r => r.StatusCode));
        Assert.Equal(HttpStatusCode.Unauthorized, luisOldToken.StatusCode); // its token says member: it signs in again
        Assert.Equal(HttpStatusCode.Unauthorized, beaOldToken.StatusCode); // its token says admin: refused at once
        Assert.Equal(HttpStatusCode.Forbidden, beaSignedInAgain.StatusCode); // a new token carries the new role
        Assert.Equal(2, audit.Entries.Count(e => e.Message.Contains(" made member ", StringComparison.Ordinal))); // not the unchanged one
        await using var db = postgres.CreateContext();
        Assert.Equal(MemberRole.Admin, (await db.Members.SingleAsync(m => m.Id == luis.MemberId, Ct)).Role);
    }

    [Fact]
    public async Task A_role_change_is_refused_for_yourself_unknown_or_deactivated_members_and_without_a_role()
    {
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var admin = await SignedInAsync(factory, MemberRole.Admin);
        using var member = await SignedInAsync(factory, MemberRole.Member);
        using var deactivate = await admin.Client.PostAsync(Uri($"/api/members/{member.MemberId}/deactivate"), null, Ct);

        using var self = await ChangeRoleAsync(admin.Client, admin.MemberId, MemberRole.Member);
        using var unknown = await ChangeRoleAsync(admin.Client, Guid.CreateVersion7(), MemberRole.Admin);
        using var deactivated = await ChangeRoleAsync(admin.Client, member.MemberId, MemberRole.Admin);
        using var missing = await admin.Client.PostAsJsonAsync(Uri($"/api/members/{member.MemberId}/role"), new ChangeRoleRequest(null), ContractJson.Options, Ct);
        using var unknownRole = await admin.Client.PostAsync(
            Uri($"/api/members/{member.MemberId}/role"), new StringContent("""{"role":"owner"}""", System.Text.Encoding.UTF8, "application/json"), Ct);

        Assert.Equal(HttpStatusCode.Conflict, self.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, deactivated.StatusCode);
        Assert.Equal((HttpStatusCode.BadRequest, HttpStatusCode.BadRequest), (missing.StatusCode, unknownRole.StatusCode));
    }

    [Fact]
    public async Task Every_member_reads_the_familys_names_and_nothing_more()
    {
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var member = await SignedInAsync(factory, MemberRole.Member);

        using var response = await member.Client.GetAsync(Uri("/api/members/names"), Ct);
        var names = await response.Content.ReadFromJsonAsync<List<FamilyMemberResponse>>(ContractJson.Options, Ct);

        Assert.Contains(names!, m => m.Id == member.MemberId && m.DisplayName == member.Name && m.Active);
        Assert.DoesNotContain("role", await response.Content.ReadAsStringAsync(Ct), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Each_member_sets_their_own_colour_which_the_family_s_names_carry()
    {
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var member = await SignedInAsync(factory, MemberRole.Member);
        using var anonymous = factory.CreateClient();

        using var set = await member.Client.PutAsJsonAsync(Uri("/api/me/color"), new MemberColorRequest("#ff7fa8"), ContractJson.Options, Ct);
        using var refused = await member.Client.PutAsJsonAsync(Uri("/api/me/color"), new MemberColorRequest("#819683"), ContractJson.Options, Ct); // the household's
        using var noToken = await anonymous.PutAsJsonAsync(Uri("/api/me/color"), new MemberColorRequest("#5BD46A"), ContractJson.Options, Ct);

        Assert.Equal(HttpStatusCode.NoContent, set.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("color", (await refused.Content.ReadFromJsonAsync<ValidationProblemDetails>(ContractJson.Options, Ct))!.Errors.Keys);
        Assert.Equal(HttpStatusCode.Unauthorized, noToken.StatusCode);
        var names = await member.Client.GetFromJsonAsync<List<FamilyMemberResponse>>(Uri("/api/members/names"), ContractJson.Options, Ct);
        Assert.Equal("#FF7FA8", names!.Single(m => m.Id == member.MemberId).Color);
    }

    [Fact]
    public async Task An_admin_sets_another_members_colour_from_familia()
    {
        var audit = new CapturingLogger<AdminAudit>();
        await using var api = new ApiFactory(postgres.ConnectionString);
        await using var factory = api.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddSingleton<ILogger<AdminAudit>>(audit)));
        using var admin = await SignedInAsync(factory, MemberRole.Admin);
        using var member = await SignedInAsync(factory, MemberRole.Member);
        using var gone = await SignedInAsync(factory, MemberRole.Member);
        using var deactivate = await admin.Client.PostAsync(Uri($"/api/members/{gone.MemberId}/deactivate"), null, Ct);

        using var set = await SetColorAsync(admin.Client, member.MemberId, "#ff7fa8");
        using var refused = await SetColorAsync(admin.Client, member.MemberId, "#819683"); // the household's
        using var unknown = await SetColorAsync(admin.Client, Guid.CreateVersion7(), "#FF7FA8");
        using var deactivated = await SetColorAsync(admin.Client, gone.MemberId, "#FF7FA8");

        Assert.Equal(HttpStatusCode.NoContent, set.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("color", (await refused.Content.ReadFromJsonAsync<ValidationProblemDetails>(ContractJson.Options, Ct))!.Errors.Keys);
        Assert.Equal((HttpStatusCode.NotFound, HttpStatusCode.Conflict), (unknown.StatusCode, deactivated.StatusCode));
        var members = await admin.Client.GetFromJsonAsync<List<MemberResponse>>(Uri("/api/members"), ContractJson.Options, Ct);
        Assert.Equal("#FF7FA8", members!.Single(m => m.Id == member.MemberId).Color);
        var logged = Assert.Single(audit.Entries, e => e.Message.Contains(" set the colour of member ", StringComparison.Ordinal)); // only the one set
        Assert.Contains(member.MemberId.ToString(), logged.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Members_see_only_their_own_devices()
    {
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var member = await SignedInAsync(factory, MemberRole.Member);
        using var other = await SignedInAsync(factory, MemberRole.Member);

        var devices = await member.Client.GetFromJsonAsync<List<DeviceResponse>>(Uri("/api/me/devices"), ContractJson.Options, Ct);

        Assert.Equal([member.DeviceId], devices!.Select(d => d.Id));
    }

    private static Uri Uri(string path) => new(path, UriKind.Relative);

    private static Task<HttpResponseMessage> SetColorAsync(HttpClient client, Guid memberId, string color) =>
        client.PutAsJsonAsync(Uri($"/api/members/{memberId}/color"), new MemberColorRequest(color), ContractJson.Options, Ct);

    private static Task<HttpResponseMessage> ChangeRoleAsync(HttpClient client, Guid memberId, MemberRole role) =>
        client.PostAsJsonAsync(Uri($"/api/members/{memberId}/role"), new ChangeRoleRequest(role), ContractJson.Options, Ct);

    private static Task<HttpResponseMessage> SendAsync(HttpClient client, string method, string path) =>
        method switch
        {
            "GET" => client.GetAsync(Uri(path), Ct),
            "PUT" => client.PutAsJsonAsync(Uri(path), new MemberColorRequest("#FF7FA8"), ContractJson.Options, Ct),
            _ => client.PostAsJsonAsync(Uri(path), new AddMemberRequest("Anyone"), ContractJson.Options, Ct),
        };

    private Task<AuthTestData.SignedIn> SignedInAsync(WebApplicationFactory<Program> factory, MemberRole role) =>
        AuthTestData.SignedInAsync(postgres, factory, role, Ct);

    private static string Token(Guid deviceId, Guid memberId, MemberRole role) => AuthTestData.Token(deviceId, memberId, role);
}
