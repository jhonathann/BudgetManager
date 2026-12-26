using System.Net;
using BudgetManager.Contracts.Auth;
using BudgetManager.Ui.Auth;
using BudgetManager.Ui.Shell;
using Microsoft.Extensions.DependencyInjection;

namespace BudgetManager.Ui.Tests.Shell;

public class ApiClientTests : UiTestContext
{
    private ApiClient Client => Services.GetRequiredService<ApiClient>();

    [Fact]
    public async Task It_reads_a_contract_with_the_access_token()
    {
        var me = await Client.GetAsync<MeResponse>("api/me");

        Assert.Equal((HttpStatusCode.OK, Member), (me.Status!.Value, me.Value));
        Assert.Equal("Bearer access-1", Api.Requests.Single().Headers.Authorization!.ToString());
    }

    [Theory]
    [InlineData("https://elsewhere.example/api/me")] // another site
    [InlineData("//elsewhere.example/api/me")] // another site, the scheme left out
    [InlineData("\\\\elsewhere.example/api/me")]
    [InlineData("/api/me")] // from the site's root, not the API's address
    [InlineData(" api/me")]
    [InlineData("api/../health")] // out of api/
    [InlineData("api/..\\health")]
    [InlineData("api/%2e%2e/health")] // encoded dots are dots too
    [InlineData("api/.%2E/health")]
    [InlineData("api/categories/x/..")] // a dot segment, even one that stays under api/
    [InlineData("api/./me")]
    [InlineData("api/me/%2E")]
    [InlineData("api/members\\..\\me")]
    [InlineData("api/.. ")] // spaces and control characters, which the address would drop at the end
    [InlineData("api/me/.\t")]
    [InlineData("api/x/..\r\n")]
    [InlineData("api/movements?q=caf\u00E9 pan")] // query text unescaped
    [InlineData("API/me")]
    [InlineData("javascript:api/me")]
    [InlineData("")]
    public async Task Anything_but_the_apis_own_paths_is_refused_before_the_token_is_sent(string path)
    {
        await Assert.ThrowsAsync<ArgumentException>(() => Client.GetAsync<MeResponse>(path));
        await Assert.ThrowsAsync<ArgumentException>(() => Client.PostAsync(path));
        await Assert.ThrowsAsync<ArgumentException>(() => Client.PutAsync(path, new AddMemberRequest("Luis")));
        await Assert.ThrowsAsync<ArgumentException>(() => Client.DeleteAsync(path));

        Assert.Empty(Api.Requests); // nothing went anywhere
    }

    [Theory]
    [InlineData("api/movements?month=2026-12&q=caf%C3%A9%20%2F%20pan")]
    [InlineData("api/movements?month=2026-12&q=..%2F..")] // dots in the query are text
    [InlineData("api/movements/..x")] // a segment that only starts with dots
    [InlineData("api/members/0198a2b4-0000-7000-8000-000000000001/pairing-codes")]
    public async Task The_apis_own_paths_with_their_query_are_sent_as_given(string path)
    {
        await Client.GetAsync<MeResponse>(path);

        Assert.Equal("https://localhost/" + path, Api.Requests.Single().RequestUri!.AbsoluteUri); // as sent, to the API's host
    }

    [Fact]
    public async Task At_an_address_with_a_folder_the_apis_paths_are_the_ones_under_it()
    {
        var client = new ApiClient(new HttpClient(Api) { BaseAddress = new Uri("https://localhost/budget/") }, Services.GetRequiredService<DeviceSession>());

        await client.GetAsync<MeResponse>("api/me");
        await Assert.ThrowsAsync<ArgumentException>(() => client.GetAsync<MeResponse>("api/../../api/me")); // not the site's root api/

        Assert.Equal("https://localhost/budget/api/me", Api.Requests.Single().RequestUri!.AbsoluteUri);
    }

    [Fact]
    public async Task A_request_whose_window_closed_meanwhile_counts_as_unanswered()
    {
        // #142: Back disposes a closed window's services, its HttpClient too, while a send may still be starting.
        var http = new HttpClient(Api) { BaseAddress = new Uri("https://localhost/") };
        var client = new ApiClient(http, Services.GetRequiredService<DeviceSession>());
        http.Dispose();

        var result = await client.PostAsync("api/movements", new AddMemberRequest("Luis"));

        Assert.Null(result.Status); // kept, as with no connection
    }

    [Fact]
    public async Task A_refused_token_is_forgotten_and_the_request_tried_once_more()
    {
        Api.FailOnce("api/me", HttpStatusCode.Unauthorized);

        Assert.Equal(Member, (await Client.GetAsync<MeResponse>("api/me")).Value);
        Assert.Equal(1, Calls("forget"));
        Assert.Equal(2, Api.Requests.Count);
    }

    [Fact]
    public async Task Refused_twice_it_gives_up()
    {
        Api.Respond("api/me", HttpStatusCode.Unauthorized);

        Assert.Equal(HttpStatusCode.Unauthorized, (await Client.GetAsync<MeResponse>("api/me")).Status);
        Assert.Equal(2, Api.Requests.Count);
    }

    [Fact]
    public async Task A_post_sends_its_contract_and_reads_the_answer()
    {
        var code = new PairingCodeResponse(Guid.CreateVersion7(), "K7QM-2XPF", Now);
        Api.Answer("api/members", code, "POST", HttpStatusCode.Created);

        var result = await Client.PostAsync<PairingCodeResponse>("api/members", new AddMemberRequest("Luis"));

        Assert.Equal((HttpStatusCode.Created, code, true), (result.Status!.Value, result.Value, result.Succeeded));
        Assert.Equal("""{"displayName":"Luis"}""", Api.Bodies[Api.Requests.Single()]);
    }

    [Theory]
    [InlineData(HttpStatusCode.NoContent, true)]
    [InlineData(HttpStatusCode.Conflict, false)]
    public async Task A_post_without_a_body_reports_its_status(HttpStatusCode status, bool succeeded)
    {
        Api.Respond("api/devices/x/revoke", status, "POST");

        var result = await Client.PostAsync<PairingCodeResponse>("api/devices/x/revoke");

        Assert.Equal((status, (PairingCodeResponse?)null, succeeded), (result.Status!.Value, result.Value, result.Succeeded));
        var plain = await Client.PostAsync("api/devices/x/revoke");
        Assert.Equal((status, succeeded), (plain.Status!.Value, plain.Succeeded));
        Assert.Null(Api.Bodies[Api.Requests[0]]);
    }

    [Theory]
    [InlineData(HttpStatusCode.NoContent, true)]
    [InlineData(HttpStatusCode.NotFound, false)]
    public async Task A_delete_reports_its_status(HttpStatusCode status, bool succeeded)
    {
        Api.Respond("api/income/x", status, "DELETE");

        var result = await Client.DeleteAsync("api/income/x");

        Assert.Equal((status, succeeded), (result.Status!.Value, result.Succeeded));
        Assert.Single(Api.To("api/income/x", "DELETE"));
    }

    [Theory]
    [InlineData(HttpStatusCode.Continue, false)]
    [InlineData(HttpStatusCode.OK, true)]
    [InlineData(HttpStatusCode.MultipleChoices, false)]
    public void Only_a_2xx_status_succeeded(HttpStatusCode status, bool succeeded) =>
        Assert.Equal(succeeded, new ApiResult<string>(status, null).Succeeded);

    [Theory]
    [InlineData("""{"title":"Taken.","errors":{"displayName":["Taken."]}}""", "displayName")]
    [InlineData("""{"title":"You can't change your own role."}""", null)] // a conflict about no field
    [InlineData("""{"errors":["not an object"]}""", null)]
    [InlineData("""["not a problem"]""", null)]
    [InlineData("not json", null)]
    public async Task A_refusal_says_which_field_it_is_about_if_any(string body, string? field)
    {
        Api.Raw("api/members", HttpStatusCode.Conflict, body, "POST");

        var result = await Client.PostAsync("api/members", new AddMemberRequest("Luis"));

        Assert.Equal((HttpStatusCode.Conflict, field), (result.Status, result.Field));
    }

    [Fact]
    public async Task A_request_that_times_out_has_no_status()
    {
        Api.TimesOut("api/me"); // a slow phone network: HttpClient gives up

        Assert.Null((await Client.GetAsync<MeResponse>("api/me")).Status);
    }

    [Fact]
    public async Task A_post_that_cannot_be_sent_has_no_status()
    {
        SignIn.SetResult(new AuthResult(0));

        var result = await Client.PostAsync<PairingCodeResponse>("api/members", new AddMemberRequest("Luis"));

        Assert.Equal((null, false), ((HttpStatusCode?)result.Status, result.Succeeded));
        Assert.Null((await Client.PostAsync("api/devices/x/revoke")).Status);
    }

    [Fact]
    public async Task Without_an_access_token_or_a_server_it_reads_nothing()
    {
        SignIn.SetResult(new AuthResult(0));
        Assert.Equal(new ApiResult<MeResponse>(null, null), await Client.GetAsync<MeResponse>("api/me"));
        Assert.Empty(Api.Requests);

        SignIn.SetResult(SignedIn());
        Api.Unreachable("api/me");
        Assert.Null((await Client.GetAsync<MeResponse>("api/me")).Status);
    }
}
