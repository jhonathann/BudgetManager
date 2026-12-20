using System.Net;
using BudgetManager.Contracts.Auth;
using BudgetManager.Domain.Members;
using BudgetManager.Ui.Auth;
using BudgetManager.Ui.Shell;

namespace BudgetManager.Ui.Tests.Auth;

public class AccountMenuTests : UiTestContext
{
    private const string LastAdmin = "Es el último dispositivo de administración activo";
    private const string Unknown = "No se pudo comprobar si es el último dispositivo de administración";

    [Fact]
    public void Signing_out_after_confirming_shows_pairing()
    {
        Auth.Setup<int>("signOut", i => (string)i.Arguments[0]! == "access-1").SetResult(204);
        var app = SignedInApp();

        var message = ConfirmSignOut(app);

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

        ConfirmSignOut(app);

        app.WaitForAssertion(() => Assert.Contains("No se pudo cerrar la sesión", app.Markup, StringComparison.Ordinal));
        Assert.Equal(SessionState.SignedIn, Session.State);
    }

    [Fact]
    public void A_sign_out_whose_script_fails_is_not_done()
    {
        Auth.Setup<int>("signOut", _ => true).SetException(new Microsoft.JSInterop.JSException("keepalive not supported"));
        var app = SignedInApp();

        ConfirmSignOut(app);

        app.WaitForAssertion(() => Assert.Contains("No se pudo cerrar la sesión", app.Markup, StringComparison.Ordinal));
        Assert.Equal(SessionState.SignedIn, Session.State);
    }

    [Fact]
    public void A_sign_out_that_already_happened_counts_as_done()
    {
        // The token was refused: the device was revoked meanwhile, or an earlier sign-out's answer was lost.
        Auth.Setup<int>("signOut", _ => true).SetResult(401);
        Auth.SetupVoid("forget", _ =>
        {
            SignIn.SetResult(new AuthResult(401)); // then asking the server: no longer paired
            return true;
        }).SetVoidResult();
        var app = SignedInApp();

        ConfirmSignOut(app);

        app.WaitForAssertion(() => Assert.Equal("Vincular este dispositivo", app.Find("h1").TextContent));
        Assert.Equal(1, Calls("forget"));
    }

    [Fact]
    public void A_sign_out_refused_for_a_stale_token_signs_in_again_and_signs_out()
    {
        // The member's role changed since the token was issued: the server refuses it, a fresh one works.
        Auth.Setup<int>("signOut", i => (string)i.Arguments[0]! == "access-1").SetResult(401);
        Auth.Setup<int>("signOut", i => (string)i.Arguments[0]! == "access-2").SetResult(204);
        Auth.SetupVoid("forget", _ =>
        {
            SignIn.SetResult(SignedIn("access-2"));
            return true;
        }).SetVoidResult();
        var app = SignedInApp();

        ConfirmSignOut(app);

        app.WaitForAssertion(() => Assert.Equal("Vincular este dispositivo", app.Find("h1").TextContent));
        Assert.Equal(2, Calls("signOut"));
    }

    [Fact]
    public void A_refused_sign_out_on_a_device_still_paired_is_not_done()
    {
        Auth.Setup<int>("signOut", _ => true).SetResult(401);
        var app = SignedInApp();

        ConfirmSignOut(app);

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

        app.WaitForAssertion(() => Assert.Empty(app.FindAll(".mud-dialog")));
        Assert.Equal(0, Calls("signOut"));
        Assert.Equal(SessionState.SignedIn, Session.State);
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(2, false)]
    public void The_only_admin_on_their_last_device_is_warned(int activeDevices, bool warned)
    {
        AsAdmin(activeDevices);
        var app = SignedInApp();

        var dialog = OpenDialog(app);

        Assert.Equal(warned, dialog.Contains(LastAdmin, StringComparison.Ordinal));
        Assert.DoesNotContain(Unknown, dialog, StringComparison.Ordinal);
    }

    [Fact]
    public void An_admin_whose_member_list_cannot_be_read_is_told_it_was_not_checked()
    {
        Api.Answer("api/me", Member with { Role = MemberRole.Admin });
        Api.Respond("api/members", HttpStatusCode.InternalServerError);
        var app = SignedInApp();

        Assert.Contains(Unknown, OpenDialog(app), StringComparison.Ordinal);
    }

    [Fact]
    public void The_member_list_is_read_with_a_fresh_token_after_a_refusal()
    {
        AsAdmin(activeDevices: 1);
        Api.FailOnce("api/members", HttpStatusCode.Unauthorized); // say, the tab sat idle past its token
        var app = SignedInApp();

        Assert.Contains(LastAdmin, OpenDialog(app), StringComparison.Ordinal);
        Assert.Equal(1, Calls("forget"));
    }

    private void AsAdmin(int activeDevices)
    {
        Api.Answer("api/me", Member with { Role = MemberRole.Admin });
        Api.Answer("api/members", new List<MemberResponse>
        {
            Admin(activeDevices),
            Admin(1) with { DeactivatedAt = Now }, // deactivated: doesn't count
            new(Guid.CreateVersion7(), "Luis", MemberRole.Member, null, [Device(revoked: false)]),
        });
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
        app.Find("button[aria-label='Cuenta']").Click(); // the button itself is named, for screen readers
        app.WaitForAssertion(() => app.FindAll(".mud-menu-item").Single(e => e.TextContent.Contains("Cerrar sesión", StringComparison.Ordinal)).Click());
    }

    private static string OpenDialog(IRenderedComponent<Routes> app)
    {
        OpenSignOut(app);
        app.WaitForAssertion(() => app.Find(".mud-dialog"));
        return app.Find(".mud-dialog .mud-dialog-content").TextContent.Trim();
    }

    private static string ConfirmSignOut(IRenderedComponent<Routes> app)
    {
        var message = OpenDialog(app);
        app.FindAll(".mud-dialog button").Single(b => b.TextContent.Contains("Cerrar sesión", StringComparison.Ordinal)).Click();
        return message;
    }
}
