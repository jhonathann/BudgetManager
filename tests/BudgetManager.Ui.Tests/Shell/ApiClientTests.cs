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

        Assert.Equal(Member, me);
        Assert.Equal("Bearer access-1", Api.Requests.Single().Headers.Authorization!.ToString());
    }

    [Fact]
    public async Task A_refused_token_is_forgotten_and_the_request_tried_once_more()
    {
        Api.FailOnce("api/me", HttpStatusCode.Unauthorized);

        Assert.Equal(Member, await Client.GetAsync<MeResponse>("api/me"));
        Assert.Equal(1, Calls("forget"));
        Assert.Equal(2, Api.Requests.Count);
    }

    [Fact]
    public async Task Refused_twice_it_gives_up()
    {
        Api.Fail("api/me", HttpStatusCode.Unauthorized);

        Assert.Null(await Client.GetAsync<MeResponse>("api/me"));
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
        Api.Fail("api/devices/x/revoke", status, "POST");

        var result = await Client.PostAsync<PairingCodeResponse>("api/devices/x/revoke");

        Assert.Equal((status, (PairingCodeResponse?)null, succeeded), (result.Status!.Value, result.Value, result.Succeeded));
        Assert.Equal(status, await Client.PostAsync("api/devices/x/revoke"));
        Assert.Null(Api.Bodies[Api.Requests[0]]);
    }

    [Theory]
    [InlineData(HttpStatusCode.Continue, false)]
    [InlineData(HttpStatusCode.OK, true)]
    [InlineData(HttpStatusCode.MultipleChoices, false)]
    public void Only_a_2xx_status_succeeded(HttpStatusCode status, bool succeeded) =>
        Assert.Equal(succeeded, new ApiResult<string>(status, null).Succeeded);

    [Fact]
    public async Task A_post_that_cannot_be_sent_has_no_status()
    {
        SignIn.SetResult(new AuthResult(0));

        var result = await Client.PostAsync<PairingCodeResponse>("api/members", new AddMemberRequest("Luis"));

        Assert.Equal((null, false), ((HttpStatusCode?)result.Status, result.Succeeded));
        Assert.Null(await Client.PostAsync("api/devices/x/revoke"));
    }

    [Fact]
    public async Task Without_an_access_token_or_a_server_it_reads_nothing()
    {
        SignIn.SetResult(new AuthResult(0));
        Assert.Null(await Client.GetAsync<MeResponse>("api/me"));
        Assert.Empty(Api.Requests);

        SignIn.SetResult(SignedIn());
        Api.Unreachable("api/me");
        Assert.Null(await Client.GetAsync<MeResponse>("api/me"));
    }
}
