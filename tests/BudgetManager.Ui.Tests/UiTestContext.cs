using BudgetManager.Contracts.Auth;
using BudgetManager.Domain.Members;
using BudgetManager.Ui.Auth;
using BudgetManager.Ui.Shell;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace BudgetManager.Ui.Tests;

/// <summary>
/// A bUnit context with the services the screens get in the app (AddBudgetUi), a fake API, a fake auth.js and a
/// fake clock. By default the device is paired and signs in as an ordinary member.
/// </summary>
public abstract class UiTestContext : BunitContext
{
    protected static readonly DateTimeOffset Now = new(2026, 12, 13, 15, 0, 0, TimeSpan.Zero);

    protected static readonly MeResponse Member = new(Guid.CreateVersion7(), "Ana", MemberRole.Member, Guid.CreateVersion7());

    protected UiTestContext()
    {
        // MudBlazor calls JavaScript (popovers, scroll, resize); these tests check what is rendered, not those calls.
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddBudgetUi();
        Services.AddSingleton<TimeProvider>(Clock);
        Services.AddSingleton(new HttpClient(Api) { BaseAddress = new Uri("https://localhost/") });

        Auth = JSInterop.SetupModule(DeviceSession.Module);
        Auth.SetupVoid("onSignedOutElsewhere", _ => true).SetVoidResult();
        SignIn = Auth.Setup<SignInResult>("signIn");
        SignIn.SetResult(SignedIn());
        Api.Answer("api/me", Member);
    }

    protected FakeApi Api { get; } = new();

    protected FakeTimeProvider Clock { get; } = new(Now);

    protected BunitJSModuleInterop Auth { get; }

    protected JSRuntimeInvocationHandler<SignInResult> SignIn { get; }

    /// <summary>What auth.js answers for a successful sign-in: an access token valid for 15 minutes.</summary>
    protected static SignInResult SignedIn(string token = "access-1") => new(200, token, Now.AddMinutes(15));

    protected DeviceSession Session => Services.GetRequiredService<DeviceSession>();
}
