using System.Text.Json;
using BudgetManager.Contracts;
using BudgetManager.Contracts.Auth;
using BudgetManager.Domain.Members;
using BudgetManager.Ui.Auth;
using BudgetManager.Ui.Shell;
using Microsoft.Extensions.DependencyInjection;

namespace BudgetManager.Ui.Tests;

/// <summary>
/// A bUnit context with the services the screens get in the app (AddBudgetUi), a fake API and a fake auth.js.
/// By default the device is paired and signs in as an ordinary member.
/// </summary>
public abstract class UiTestContext : BunitContext
{
    protected static readonly DateTimeOffset Now = new(2026, 12, 13, 15, 0, 0, TimeSpan.Zero);

    protected static readonly MeResponse Member = new(Guid.CreateVersion7(), "Ana", MemberRole.Member, Guid.CreateVersion7());

    protected UiTestContext()
    {
        // MudBlazor calls JavaScript (popovers, scroll, resize); these tests check what is rendered, not those calls.
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddBudgetUi(new Uri("https://localhost/"));
        Services.AddScoped(_ => new HttpClient(Api) { BaseAddress = new Uri("https://localhost/") });

        Auth = JSInterop.SetupModule(DeviceSession.Module);
        Auth.Setup<int>("subscribe", _ => true).SetResult(7);
        Auth.SetupVoid("unsubscribe", _ => true).SetVoidResult();
        Auth.SetupVoid("forget", _ => true).SetVoidResult();
        SignIn = Auth.Setup<AuthResult>("signIn");
        SignIn.SetResult(SignedIn());
        Api.Answer("api/me", Member);
    }

    protected FakeApi Api { get; } = new();

    protected BunitJSModuleInterop Auth { get; }

    protected JSRuntimeInvocationHandler<AuthResult> SignIn { get; }

    protected DeviceSession Session => Services.GetRequiredService<DeviceSession>();

    /// <summary>What auth.js answers for a successful sign-in: the server's body, with an access token.</summary>
    protected static AuthResult SignedIn(string token = "access-1", bool paired = false) =>
        new(200, JsonSerializer.Serialize(new TokenResponse(token, Now.AddMinutes(15), DeviceToken: null), ContractJson.Options), paired);

    protected int Calls(string function) => JSInterop.Invocations.Count(i => i.Identifier == function);
}
