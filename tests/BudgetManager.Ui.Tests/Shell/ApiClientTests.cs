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
