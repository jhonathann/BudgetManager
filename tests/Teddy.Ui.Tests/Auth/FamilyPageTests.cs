using System.Net;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Teddy.Contracts.Auth;
using Teddy.Domain.Members;
using Teddy.Ui.Auth;
using Teddy.Ui.Shell;

namespace Teddy.Ui.Tests.Auth;

public class FamilyPageTests : UiTestContext
{
    private static readonly MeResponse AdminMe = Member with { Role = MemberRole.Admin, DisplayName = "Admin" };
    private static readonly DeviceResponse ThisDevice = Device("Mi portátil", AdminMe.DeviceId);
    private static readonly DeviceResponse Phone = Device("Teléfono de Luis") with { PairedByDeviceId = AdminMe.DeviceId };
    private static readonly MemberResponse Me = new(AdminMe.MemberId, "Admin", MemberRole.Admin, null, [ThisDevice], "#5BD46A");
    private static readonly MemberResponse Luis = new(Guid.CreateVersion7(), "Luis", MemberRole.Member, null,
        [Phone, Device("Tableta vieja") with { RevokedAt = Now, RevokedReason = RevocationReason.Admin, PairedByDeviceId = Guid.CreateVersion7() }], "#B69CFF");
    private static readonly MemberResponse Former = new(Guid.CreateVersion7(), "Ex", MemberRole.Member, Now,
        [Device("Su teléfono") with { RevokedAt = Now, RevokedReason = RevocationReason.Admin }], "#7FB2FF");
    private static readonly PairingCodeResponse Code = new(Luis.Id, "Q3RT-8XMZ", Now.AddMinutes(10));

    public FamilyPageTests()
    {
        Api.Answer("api/me", AdminMe);
        Api.Answer("api/members", new List<MemberResponse> { Me, Luis, Former });
    }

    [Fact]
    public void Members_and_their_devices_are_listed_with_what_an_admin_can_do()
    {
        var page = Open();

        var cards = page.FindAll(".family-member");
        Assert.Equal("Familia", page.Find("h1").TextContent);
        Assert.Equal(["Admin", "Luis", "Ex"], cards.Select(c => c.QuerySelector("h2")!.TextContent));
        Assert.Equal(["Administrador", "Miembro", "Miembro"], cards.Select(c => c.QuerySelector(".family-member-title .tag")!.TextContent));
        Assert.Contains("primary", cards[0].QuerySelector(".family-member-title .tag")!.ClassList); // an admin's role in purple
        Assert.Contains("Desactivado", cards[2].TextContent, StringComparison.Ordinal);
        Assert.Equal(["1 dispositivo activo", "1 dispositivo activo", "0 dispositivos activos"], cards.Select(c => c.QuerySelector(".family-member-count")!.TextContent));
        Assert.Equal(["Nuevo código"], Buttons(cards[0]));                  // not themselves (no ⋮), not their own device
        Assert.Equal(["Nuevo código", "", "Revocar", "Revocados (1)"], Buttons(cards[1])); // the ⋮; the revoked tablet folded
        Assert.Equal(["Revocados (1)"], Buttons(cards[2]));                 // deactivated: nothing to do
        Assert.Equal("Nuevo código para Luis", cards[1].QuerySelector(".family-new-code")!.GetAttribute("aria-label"));
        Assert.Contains("Este dispositivo", cards[0].TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Each_other_members_menu_offers_their_colour_their_role_and_deactivating_them_apart()
    {
        var page = Open();

        page.FindAll(".family-member")[1].QuerySelector("button[aria-label='Opciones de Luis']")!.Click();

        page.WaitForAssertion(() => Assert.Equal("Luis", page.Find(".sheet-menu .sheet-menu-what").TextContent.Trim()));
        var items = page.FindAll(".sheet-menu .mud-menu-item, .sheet-menu .mud-divider").Select(i => i.ClassList.Contains("mud-divider") ? "—" : i.TextContent.Trim()).ToList();
        Assert.Equal(["Cambiar color", "Hacer administrador", "—", "Desactivar", "Cancelar"], items);
        Assert.Contains("danger", page.FindAll(".sheet-menu .mud-menu-item").Single(i => i.TextContent.Trim() == "Desactivar").ClassList);
    }

    [Fact]
    public void Each_member_shows_in_their_colour()
    {
        var cards = Open().FindAll(".family-member");

        Assert.Equal(["--swatch: light-dark(#1E772C, #5BD46A)", "--swatch: light-dark(#6D3FE0, #B69CFF)", "--swatch: light-dark(#1D5FD1, #7FB2FF)"], cards.Select(c => c.QuerySelector(".family-avatar")!.GetAttribute("style")));
        Assert.Equal(["A", "L", "E"], cards.Select(c => c.QuerySelector(".family-avatar")!.TextContent));
    }

    [Fact]
    public void An_admin_changes_a_members_colour_without_being_asked_first()
    {
        Api.Respond($"api/members/{Luis.Id}/color", HttpStatusCode.NoContent, "PUT");
        var page = Open();

        MenuItem(page, 1, "Cambiar color");
        page.WaitForAssertion(() => Assert.Contains("Color de Luis", page.Find(".mud-dialog").TextContent, StringComparison.Ordinal));
        Assert.True(DialogButtonElement(page, "Guardar").HasAttribute("disabled")); // their colour now: nothing to save yet
        PickColor(page, "#FF7FA8");
        DialogButton(page, "Guardar");

        page.WaitForAssertion(() => Assert.Equal(2, Api.To("api/members").Count()));
        Assert.Equal("""{"color":"#FF7FA8"}""", Api.Bodies[Api.To($"api/members/{Luis.Id}/color", "PUT").Single()]);
    }

    [Fact]
    public void Cancelling_a_colour_changes_nothing()
    {
        var page = Open();

        MenuItem(page, 1, "Cambiar color");
        page.WaitForAssertion(() => page.Find(".mud-dialog"));
        PickColor(page, "#FF7FA8");
        DialogButton(page, "Cancelar");

        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".mud-dialog")));
        Assert.Empty(Api.To($"api/members/{Luis.Id}/color", "PUT"));
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, "Ese color ya no está disponible: elige otro.", 1)]
    [InlineData(HttpStatusCode.Conflict, "Ese miembro ya está desactivado: la lista se actualizó.", 2)]
    [InlineData(HttpStatusCode.InternalServerError, "No se pudo cambiar el color. Inténtalo de nuevo.", 1)]
    public void A_colour_that_cannot_be_set_says_why(HttpStatusCode status, string message, int loads)
    {
        if (status == HttpStatusCode.BadRequest)
        {
            Api.Raw($"api/members/{Luis.Id}/color", status, """{"errors":{"color":["Not in the palette."]}}""", "PUT");
        }
        else
        {
            Api.Respond($"api/members/{Luis.Id}/color", status, "PUT");
        }

        var page = Open();
        MenuItem(page, 1, "Cambiar color");
        page.WaitForAssertion(() => page.Find(".mud-dialog"));
        PickColor(page, "#FF7FA8");
        DialogButton(page, "Guardar");

        page.WaitForAssertion(() => Assert.Contains(message, page.Markup, StringComparison.Ordinal));
        Assert.Equal(loads, Api.To("api/members").Count());
    }

    [Fact]
    public void Each_device_says_which_device_issued_its_code()
    {
        var page = Open();
        page.FindAll(".family-member")[1].QuerySelector(".device-revoked-toggle")!.Click(); // the revoked tablet
        var cards = page.FindAll(".family-member");

        Assert.Contains("con un código del servidor", cards[0].TextContent, StringComparison.Ordinal);    // bootstrap
        Assert.Contains("desde «Mi portátil»", cards[1].QuerySelectorAll(".device")[0].TextContent, StringComparison.Ordinal);
        Assert.DoesNotContain("desde", cards[1].QuerySelectorAll(".device")[1].TextContent, StringComparison.Ordinal); // issuer not listed
        Assert.Empty(cards[1].QuerySelector(".device.revoked")!.QuerySelectorAll("button")); // opened, still no «Revocar»
        Assert.Equal(["Revocar"], Buttons(cards[1]).Where(b => b == "Revocar")); // only the active phone's
    }

    [Fact]
    public void While_the_list_loads_it_says_so()
    {
        var release = Api.Hold("api/members");

        var page = Navigate();

        page.WaitForAssertion(() => page.Find("[aria-label='Cargando']"));
        release.SetResult();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll(".family-member")));
    }

    [Fact]
    public void Only_an_admin_sees_the_family()
    {
        Api.Answer("api/me", Member);

        var page = Navigate();

        page.WaitForAssertion(() => Assert.Contains("Solo quien administra", page.Markup, StringComparison.Ordinal));
        Assert.Empty(Api.To("api/members"));
    }

    [Fact]
    public async Task A_member_made_an_admin_sees_the_family_once_a_new_token_arrives()
    {
        Api.Answer("api/me", Member);
        var page = Navigate();
        page.WaitForAssertion(() => Assert.Contains("Solo quien administra", page.Markup, StringComparison.Ordinal));
        Assert.DoesNotContain("Familia", Menu(page));

        Api.Answer("api/me", AdminMe);
        SignIn.SetResult(SignedIn(Jwt("""{"role":"admin"}""")));
        await page.InvokeAsync(Session.AccessTokenAsync); // the next request from any screen gets the new token

        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll(".family-member")));
        Assert.Contains("Familia", Menu(page));
    }

    [Fact]
    public async Task An_admin_made_a_member_no_longer_sees_the_family()
    {
        var page = Open();

        Api.Answer("api/me", Member);
        SignIn.SetResult(SignedIn(Jwt("""{"role":"member"}""")));
        await page.InvokeAsync(Session.AccessTokenAsync);

        page.WaitForAssertion(() => Assert.Contains("Solo quien administra", page.Markup, StringComparison.Ordinal));
        Assert.Empty(page.FindAll(".family-member"));
        Assert.DoesNotContain("Familia", Menu(page));
    }

    [Fact]
    public void A_list_that_cannot_be_loaded_offers_to_retry()
    {
        Api.Respond("api/members", HttpStatusCode.InternalServerError);
        var page = Navigate();
        page.WaitForAssertion(() => Assert.Contains("No se pudo cargar la familia", page.Markup, StringComparison.Ordinal));

        Api.Answer("api/members", new List<MemberResponse> { Me });
        page.FindAll("button").Single(b => b.TextContent.Contains("Reintentar", StringComparison.Ordinal)).Click();

        page.WaitForAssertion(() => Assert.Single(page.FindAll(".family-member")));
    }

    [Fact]
    public void Adding_a_member_shows_their_code_as_a_qr_and_refreshes_the_list()
    {
        Api.Answer("api/members", Code, "POST", HttpStatusCode.Created);
        var page = Open();

        page.Find("form input").Input(" Luis ");
        page.Find("form").Submit();

        page.WaitForAssertion(() => page.Find(".mud-dialog img"));
        var dialog = page.Find(".mud-dialog");
        Assert.Contains("Código para Luis", dialog.TextContent, StringComparison.Ordinal);
        Assert.Equal("Q3RT-8XMZ", dialog.QuerySelector(".pairing-code")!.TextContent);
        // The QR opens the site, not the page's own address (bUnit's page is http://localhost/; the site, https://localhost/).
        Assert.Equal(PairingLink.QrImage("https://localhost/pair#Q3RT-8XMZ"), dialog.QuerySelector("img")!.GetAttribute("src"));
        Assert.Contains("Vence: 3:10 p. m.", Spaces(dialog.TextContent), StringComparison.Ordinal);
        Assert.Contains("\"displayName\":\"Luis\"", Api.Bodies[Api.To("api/members", "POST").Single()], StringComparison.Ordinal);

        page.FindAll(".mud-dialog button").Single(b => b.TextContent.Contains("Listo", StringComparison.Ordinal)).Click();
        page.WaitForAssertion(() => Assert.Equal(2, Api.To("api/members").Count()));
    }

    [Fact]
    public void A_double_tap_adds_once()
    {
        var release = Api.Hold("api/members", "POST");
        Api.Answer("api/members", Code, "POST", HttpStatusCode.Created);
        var page = Open();
        page.Find("form input").Input("Luis");

        page.Find("form").Submit();
        page.WaitForAssertion(() => Assert.True(page.FindAll("form button").Single().HasAttribute("disabled")));
        // The name waits too: what the server answers is about the name sent, so it can't land under another.
        Assert.True(page.Find("form input").HasAttribute("readonly"));
        page.Find("form").Submit();
        release.SetResult();

        page.WaitForAssertion(() => page.Find(".mud-dialog"));
        Assert.Single(Api.To("api/members", "POST"));
    }

    [Fact]
    public void A_name_the_server_refuses_is_shown_under_the_form()
    {
        Api.Raw("api/members", HttpStatusCode.BadRequest, """{"errors":{"displayName":["Too long."]}}""", "POST");
        var page = Open();

        page.Find("form input").Input("Luis");
        page.Find("form").Submit();

        page.WaitForAssertion(() => Assert.Equal("El nombre debe tener entre 1 y 100 caracteres, sin caracteres invisibles.", NameError(page)));
        Assert.Single(Api.To("api/members")); // a value to correct: nothing changed, no reload
    }

    [Theory]
    [InlineData(HttpStatusCode.Conflict, "La lista cambió mientras tanto y se actualizó.", 2)] // not about the name: reload (D29)
    [InlineData(HttpStatusCode.Forbidden, "Ya no puedes administrar la familia: tu rol cambió.", 1)]
    [InlineData(HttpStatusCode.InternalServerError, "No se pudo agregar el miembro. Inténtalo de nuevo.", 1)]
    public void A_member_that_cannot_be_added_says_why(HttpStatusCode status, string message, int loads)
    {
        Api.Respond("api/members", status, "POST");
        var page = Open();

        page.Find("form input").Input("Luis");
        page.Find("form").Submit();

        page.WaitForAssertion(() => Assert.Contains(message, page.Markup, StringComparison.Ordinal));
        Assert.Equal(loads, Api.To("api/members").Count());
        Assert.Equal("Luis", page.Find("form input").GetAttribute("value")); // kept, to try again
    }

    [Fact]
    public void A_name_already_taken_says_so()
    {
        Api.Raw("api/members", HttpStatusCode.Conflict, """{"title":"Taken.","errors":{"displayName":["Taken."]}}""", "POST");
        var page = Open();

        page.Find("form input").Input("Luis");
        page.Find("form").Submit();

        page.WaitForAssertion(() => Assert.Equal("Ya hay un miembro con ese nombre (activo o desactivado).", NameError(page)));
        page.WaitForAssertion(() => Assert.Equal(2, Api.To("api/members").Count())); // a clash: the family reloads behind the form
        Assert.Equal("Luis", page.Find("form input").GetAttribute("value"));
    }

    [Fact]
    public void Revocar_waits_while_another_change_is_sent()
    {
        var release = Api.Hold($"api/members/{Luis.Id}/pairing-codes", "POST");
        Api.Answer($"api/members/{Luis.Id}/pairing-codes", Code, "POST");
        var page = Open();

        Click(page, 1, "Nuevo código");

        page.WaitForAssertion(() => Assert.True(page.FindAll(".family-member")[1].QuerySelectorAll("button").Single(b => b.TextContent.Trim() == "Revocar").HasAttribute("disabled")));
        release.SetResult();
    }

    [Fact]
    public void A_new_code_shows_at_once_while_the_family_reloads_behind_it()
    {
        Api.Answer($"api/members/{Luis.Id}/pairing-codes", Code, "POST");
        var page = Open();
        var reload = Api.Hold("api/members");

        Click(page, 1, "Nuevo código");

        page.WaitForAssertion(() => page.Find(".mud-dialog img")); // the reload is still held
        reload.SetResult();
    }

    [Fact]
    public async Task The_family_reloads_when_the_app_returns_and_with_actualizar()
    {
        var page = Open();

        await page.InvokeAsync(() => Services.GetRequiredService<AppFocus>().OnReturned());
        page.WaitForAssertion(() => Assert.Equal(2, Api.To("api/members").Count()));
        page.Find("button[aria-label='Actualizar']").Click();

        page.WaitForAssertion(() => Assert.Equal(3, Api.To("api/members").Count()));
    }

    [Fact]
    public void A_member_sees_no_actualizar_on_familia()
    {
        Api.Answer("api/me", Member);

        var page = Navigate();

        page.WaitForAssertion(() => Assert.Contains("Solo quien administra", page.Markup, StringComparison.Ordinal));
        Assert.Empty(page.FindAll("button[aria-label='Actualizar']"));
    }

    [Fact]
    public void A_name_is_pointed_out_once_agregar_is_tried_and_clears_as_it_is_typed()
    {
        var page = Open();
        Assert.Null(NameError(page)); // not as it opens
        Assert.False(page.Find(".family-add-button").HasAttribute("disabled")); // clickable: it says what's missing

        page.Find("form").Submit();

        Assert.Equal("Escribe un nombre.", NameError(page));
        Assert.Empty(Api.To("api/members", "POST"));
        page.Find("form input").Input("Luis");
        page.WaitForAssertion(() => Assert.Null(NameError(page)));
        page.Find("form input").Input(" ");
        page.WaitForAssertion(() => Assert.Equal("Escribe un nombre.", NameError(page))); // still tried: spaces aren't a name
    }

    [Fact]
    public void A_refused_name_clears_as_it_is_corrected()
    {
        Api.Raw("api/members", HttpStatusCode.BadRequest, """{"errors":{"displayName":["Too long."]}}""", "POST");
        var page = Open();
        page.Find("form input").Input("Luis");
        page.Find("form").Submit();
        page.WaitForAssertion(() => Assert.NotNull(NameError(page)));

        page.Find("form input").Input("Luisa");

        page.WaitForAssertion(() => Assert.Null(NameError(page)));
    }

    [Fact]
    public void After_a_member_is_added_the_name_starts_over_unchecked()
    {
        Api.Answer("api/members", Code, "POST", HttpStatusCode.Created);
        var page = Open();
        page.Find("form input").Input("Luis");
        page.Find("form").Submit();
        page.WaitForAssertion(() => page.Find(".mud-dialog img"));

        page.FindAll(".mud-dialog button").Single(b => b.TextContent.Contains("Listo", StringComparison.Ordinal)).Click();

        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".mud-dialog")));
        Assert.Equal("", page.Find("form input").GetAttribute("value"));
        Assert.Null(NameError(page)); // empty again, but not tried yet
    }

    [Fact]
    public void A_new_code_for_a_member_shows_it()
    {
        Api.Answer($"api/members/{Luis.Id}/pairing-codes", Code, "POST");
        var page = Open();

        Click(page, 1, "Nuevo código");

        page.WaitForAssertion(() => Assert.Contains("Código para Luis", page.Find(".mud-dialog").TextContent, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError, "No se pudo generar el código. Inténtalo de nuevo.", 1)]
    [InlineData(HttpStatusCode.NotFound, "Ya no existe: la lista se actualizó.", 2)]                      // gone meanwhile
    [InlineData(HttpStatusCode.Conflict, "Ese miembro ya está desactivado: la lista se actualizó.", 2)] // deactivated elsewhere
    public void A_code_that_cannot_be_issued_says_so(HttpStatusCode status, string message, int loads)
    {
        Api.Respond($"api/members/{Luis.Id}/pairing-codes", status, "POST");
        var page = Open();

        Click(page, 1, "Nuevo código");

        page.WaitForAssertion(() => Assert.Contains(message, page.Markup, StringComparison.Ordinal));
        Assert.Equal(loads, Api.To("api/members").Count());
    }

    [Fact]
    public void Deactivating_a_member_after_confirming_refreshes_the_list()
    {
        Api.Respond($"api/members/{Luis.Id}/deactivate", HttpStatusCode.NoContent, "POST");
        var page = Open();

        MenuItem(page, 1, "Desactivar");
        Confirm(page, "Desactivar");

        page.WaitForAssertion(() => Assert.Equal(2, Api.To("api/members").Count()));
        Assert.Single(Api.To($"api/members/{Luis.Id}/deactivate", "POST"));
    }

    [Theory]
    [InlineData(MemberRole.Member, "Hacer administrador", "admin")]
    [InlineData(MemberRole.Admin, "Quitar administrador", "member")]
    public void Changing_a_role_after_confirming_refreshes_the_list(MemberRole current, string button, string sent)
    {
        Api.Answer("api/members", new List<MemberResponse> { Me, Luis with { Role = current } });
        Api.Respond($"api/members/{Luis.Id}/role", HttpStatusCode.NoContent, "POST");
        var page = Open();

        MenuItem(page, 1, button);
        page.WaitForAssertion(() => page.Find(".mud-dialog"));
        Assert.Contains(button, page.Find(".mud-dialog").TextContent, StringComparison.Ordinal);
        Confirm(page, button);

        page.WaitForAssertion(() => Assert.Equal(2, Api.To("api/members").Count()));
        Assert.Equal($"{{\"role\":\"{sent}\"}}", Api.Bodies[Api.To($"api/members/{Luis.Id}/role", "POST").Single()]);
    }

    [Fact]
    public void A_role_that_cannot_be_changed_says_so()
    {
        Api.Respond($"api/members/{Luis.Id}/role", HttpStatusCode.InternalServerError, "POST");
        var page = Open();

        MenuItem(page, 1, "Hacer administrador");
        Confirm(page, "Hacer administrador");

        page.WaitForAssertion(() => Assert.Contains("No se pudo cambiar el rol. Inténtalo de nuevo.", page.Markup, StringComparison.Ordinal));
    }

    [Fact]
    public void Cancelling_a_deactivation_changes_nothing()
    {
        var page = Open();

        MenuItem(page, 1, "Desactivar");
        Confirm(page, "Cancelar");

        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".mud-dialog")));
        Assert.Empty(Api.To($"api/members/{Luis.Id}/deactivate", "POST"));
    }

    [Fact]
    public void Revoking_a_device_after_confirming_refreshes_the_list()
    {
        Api.Respond($"api/devices/{Phone.Id}/revoke", HttpStatusCode.NoContent, "POST");
        var page = Open();

        Click(page, 1, "Revocar");
        Confirm(page, "Revocar");

        page.WaitForAssertion(() => Assert.Equal(2, Api.To("api/members").Count()));
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError, "No se pudo revocar el dispositivo. Inténtalo de nuevo.", 1)]
    [InlineData(HttpStatusCode.Conflict, "La lista cambió mientras tanto y se actualizó.", 2)]
    public void A_device_that_cannot_be_revoked_says_so(HttpStatusCode status, string message, int loads)
    {
        Api.Respond($"api/devices/{Phone.Id}/revoke", status, "POST");
        var page = Open();

        Click(page, 1, "Revocar");
        Confirm(page, "Revocar");

        page.WaitForAssertion(() => Assert.Contains(message, page.Markup, StringComparison.Ordinal));
        Assert.Equal(loads, Api.To("api/members").Count());
    }

    [Fact]
    public void An_expired_code_is_no_longer_shown()
    {
        Api.Answer($"api/members/{Luis.Id}/pairing-codes", Code, "POST");
        var page = Open();
        Click(page, 1, "Nuevo código");
        page.WaitForAssertion(() => page.Find(".mud-dialog img"));

        Clock.Advance(TimeSpan.FromMinutes(10));

        page.WaitForAssertion(() => page.Find(".mud-dialog .expired"));
        Assert.Empty(page.FindAll(".mud-dialog img"));
        Assert.DoesNotContain("Q3RT-8XMZ", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void A_code_already_expired_when_shown_says_so()
    {
        Api.Answer($"api/members/{Luis.Id}/pairing-codes", Code with { ExpiresAt = Now.AddSeconds(-1) }, "POST");
        var page = Open();

        Click(page, 1, "Nuevo código");

        page.WaitForAssertion(() => page.Find(".mud-dialog .expired"));
    }

    [Fact]
    public void Signing_out_closes_a_code_left_on_screen()
    {
        Api.Answer($"api/members/{Luis.Id}/pairing-codes", Code, "POST");
        var page = Open();
        Click(page, 1, "Nuevo código");
        page.WaitForAssertion(() => page.Find(".mud-dialog img"));

        page.InvokeAsync(Session.SignedOutElsewhere);

        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".mud-dialog")));
        Assert.DoesNotContain("Q3RT-8XMZ", page.Markup, StringComparison.Ordinal);
    }

    private IRenderedComponent<Routes> Navigate()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("/members");
        return Render<Routes>();
    }

    private IRenderedComponent<Routes> Open()
    {
        var page = Navigate();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll(".family-member")));
        return page;
    }

    private static IEnumerable<string> Menu(IRenderedComponent<Routes> page) =>
        page.FindAll("nav a, .mud-nav-link").Select(a => a.TextContent.Trim());

    private static IEnumerable<string> Buttons(AngleSharp.Dom.IElement card) =>
        card.QuerySelectorAll("button").Select(b => b.TextContent.Trim());

    private static void Click(IRenderedComponent<Routes> page, int card, string button) =>
        page.FindAll(".family-member")[card].QuerySelectorAll("button").Single(b => b.TextContent.Trim() == button).Click();

    // An item of a member's ⋮ (SheetMenu: its popover is drawn outside the card).
    private static void MenuItem(IRenderedComponent<Routes> page, int card, string item)
    {
        page.FindAll(".family-member")[card].QuerySelector("button[aria-label^='Opciones de']")!.Click();
        page.WaitForAssertion(() => page.FindAll(".sheet-menu .mud-menu-item").Single(i => i.TextContent.Trim() == item).Click());
    }

    private static void PickColor(IRenderedComponent<Routes> page, string color) =>
        page.Find($".mud-dialog input[value='{color}']").Change(color);

    // What the new member's name field says under it, when it is an error.
    private static string? NameError(IRenderedComponent<Routes> page) =>
        page.Find(".family-add-name").QuerySelector(".mud-input-helper-text.mud-input-error, .mud-input-error .mud-input-helper-text")?.TextContent.Trim();

    private static void Confirm(IRenderedComponent<Routes> page, string button)
    {
        page.WaitForAssertion(() => page.Find(".mud-dialog"));
        page.FindAll(".mud-dialog button").Single(b => b.TextContent.Contains(button, StringComparison.Ordinal)).Click();
    }
}
