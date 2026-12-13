using BudgetManager.Contracts.Auth;
using BudgetManager.Domain.Members;
using BudgetManager.Ui.Auth;
using BudgetManager.Ui.Shell;

namespace BudgetManager.Ui.Tests.Auth;

public class AccountMenuTests : UiTestContext
{
    [Fact]
    public void Signing_out_after_confirming_shows_pairing()
    {
        var signOut = Auth.Setup<int>("signOut", i => (string)i.Arguments[0]! == "access-1");
        signOut.SetResult(204);
        var app = SignedInApp();

        ConfirmSignOut(app, out var message);

        Assert.Equal("Este dispositivo dejará de tener acceso. Para volver a entrar necesitarás un código nuevo.", message);
        app.WaitForAssertion(() => Assert.Equal("Vincular este dispositivo", app.Find("h1").TextContent));
        Assert.Equal(SessionState.SignedOut, Session.State);
        Assert.DoesNotContain(Api.Requests, r => r.RequestUri!.AbsolutePath == "/api/members"); // not an admin
    }

    [Fact]
    public void A_failed_sign_out_says_so_and_stays_signed_in()
    {
        Auth.Setup<int>("signOut", _ => true).SetResult(0);
        var app = SignedInApp();

        ConfirmSignOut(app, out _);

        app.WaitForAssertion(() => Assert.Contains("No se pudo cerrar la sesión", app.Markup, StringComparison.Ordinal));
        Assert.Equal(SessionState.SignedIn, Session.State);
    }

    [Fact]
    public void Cancelling_keeps_the_device_signed_in()
    {
        var app = SignedInApp();
        OpenSignOut(app);

        app.WaitForAssertion(() => app.Find(".mud-dialog"));
        app.FindAll(".mud-dialog button").Single(b => b.TextContent.Contains("Cancelar", StringComparison.Ordinal)).Click();

        Assert.DoesNotContain(JSInterop.Invocations, i => i.Identifier == "signOut");
        Assert.Equal(SessionState.SignedIn, Session.State);
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(2, false)]
    public void The_only_admin_on_their_last_device_is_warned(int activeDevices, bool warned)
    {
        Api.Answer("api/me", Member with { Role = MemberRole.Admin });
        Api.Answer("api/members", new List<MemberResponse>
        {
            Admin(activeDevices),
            Admin(1) with { DeactivatedAt = Now }, // deactivated: doesn't count
            new(Guid.CreateVersion7(), "Luis", MemberRole.Member, null, [Device(revoked: false)]),
        });
        var app = SignedInApp();

        OpenSignOut(app);

        app.WaitForAssertion(() => app.Find(".mud-dialog"));
        Assert.Equal(warned, app.Find(".mud-dialog").TextContent.Contains("último dispositivo de administración", StringComparison.Ordinal));
    }

    private static MemberResponse Admin(int activeDevices) =>
        new(Guid.CreateVersion7(), "Admin", MemberRole.Admin, null, [.. Enumerable.Range(0, activeDevices).Select(_ => Device(revoked: false)), Device(revoked: true)]);

    private static DeviceResponse Device(bool revoked) =>
        new(Guid.CreateVersion7(), "Teléfono", DevicePlatform.Android, Now, null, revoked ? Now : null, revoked ? RevocationReason.Admin : null, null, null);

    private IRenderedComponent<Routes> SignedInApp()
    {
        var app = Render<Routes>();
        app.WaitForAssertion(() => Assert.StartsWith("Hola", app.Find("h1").TextContent, StringComparison.Ordinal));
        return app;
    }

    private static void OpenSignOut(IRenderedComponent<Routes> app)
    {
        app.Find("[aria-label='Cuenta'] button, button[aria-label='Cuenta']").Click();
        app.WaitForAssertion(() => app.FindAll(".mud-menu-item").Single(e => e.TextContent.Contains("Cerrar sesión", StringComparison.Ordinal)).Click());
    }

    private static void ConfirmSignOut(IRenderedComponent<Routes> app, out string message)
    {
        OpenSignOut(app);
        app.WaitForAssertion(() => app.Find(".mud-dialog"));
        message = app.Find(".mud-dialog .mud-dialog-content").TextContent.Trim();
        app.FindAll(".mud-dialog button").Single(b => b.TextContent.Contains("Cerrar sesión", StringComparison.Ordinal)).Click();
    }
}
