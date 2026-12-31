using System.Net;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Teddy.Contracts.Auth;
using Teddy.Domain.Members;
using Teddy.Ui.Auth;
using Teddy.Ui.Shell;

namespace Teddy.Ui.Tests.Auth;

/// <summary>«Mi perfil» (#212): the member's colour, how this device shows the app, and their devices.</summary>
public class ProfilePageTests : UiTestContext
{
    public ProfilePageTests() =>
        Api.Answer("api/members/names", new List<FamilyMemberResponse> { new(Member.MemberId, "Ana", true, "#B69CFF"), new(Guid.CreateVersion7(), "Luis", true, "#5BD46A") });

    [Fact]
    public void My_colour_shows_picked_among_the_members_palette()
    {
        Api.Answer("api/me/devices", new List<DeviceResponse> { Device("Mi portátil", Member.DeviceId) });
        Services.GetRequiredService<NavigationManager>().NavigateTo("/profile");

        var app = Render<Routes>();

        app.WaitForAssertion(() => Assert.Equal(MemberColors.Palette.Count, app.FindAll(".device-my-color input[type=radio]").Count));
        Assert.Equal("Tu color", app.Find(".device-my-color legend").TextContent);
        Assert.Equal("Lila", app.Find(".device-my-color .swatch.chosen input").GetAttribute("aria-label")); // Ana's, not Luis's
    }

    [Fact]
    public void Picking_a_colour_saves_it_as_mine_and_shows_it()
    {
        Api.Answer("api/me/devices", new List<DeviceResponse> { Device("Mi portátil", Member.DeviceId) });
        Api.Respond("api/me/color", HttpStatusCode.NoContent, "PUT");
        Services.GetRequiredService<NavigationManager>().NavigateTo("/profile");
        var app = Render<Routes>();
        app.WaitForAssertion(() => Assert.NotEmpty(app.FindAll(".device-my-color input")));
        Api.Answer("api/members/names", new List<FamilyMemberResponse> { new(Member.MemberId, "Ana", true, "#FF7FA8") }); // as saved

        app.Find(".device-my-color input[aria-label=Fucsia]").Change("#FF7FA8");

        app.WaitForAssertion(() => Assert.Equal("Fucsia", app.Find(".device-my-color .swatch.chosen input").GetAttribute("aria-label")));
        Assert.Equal("#FF7FA8", Api.Body<MemberColorRequest>(Api.To("api/me/color", "PUT").Single()).Color);
    }

    [Fact]
    public void The_look_of_this_device_is_picked_here_automatic_at_first()
    {
        Api.Answer("api/me/devices", new List<DeviceResponse> { Device("Mi portátil", Member.DeviceId) });
        Services.GetRequiredService<NavigationManager>().NavigateTo("/profile");
        var app = Render<Routes>();
        app.WaitForAssertion(() => Assert.Equal(["Automático", "Claro", "Oscuro"], app.FindAll(".theme-picker .mud-radio").Select(r => r.TextContent.Trim())));
        Assert.Equal([true, false, false], app.FindAll(".theme-picker input").Select(i => i.HasAttribute("checked")));

        app.FindAll(".theme-picker input")[2].Click();

        app.WaitForAssertion(() => Assert.Equal([false, false, true], app.FindAll(".theme-picker input").Select(i => i.HasAttribute("checked"))));
        Assert.Equal("dark", JSInterop.Invocations["teddyTheme.choose"].Single().Arguments[0]);
    }

    [Fact]
    public void The_look_just_picked_shows_picked_while_it_is_applied()
    {
        Api.Answer("api/me/devices", new List<DeviceResponse>());
        JSInterop.SetupVoid("teddyTheme.choose", _ => true); // not answered yet
        Services.GetRequiredService<NavigationManager>().NavigateTo("/profile");
        var app = Render<Routes>();
        app.WaitForAssertion(() => Assert.Equal(3, app.FindAll(".theme-picker input").Count));

        app.FindAll(".theme-picker input")[1].Click();

        app.WaitForAssertion(() => Assert.Equal([false, true, false], app.FindAll(".theme-picker input").Select(i => i.HasAttribute("checked"))));
    }

    [Fact]
    public void The_look_of_this_device_is_there_when_nothing_loads()
    {
        Api.Respond("api/me/devices", HttpStatusCode.InternalServerError); // no connection, say
        Services.GetRequiredService<NavigationManager>().NavigateTo("/profile");

        var app = Render<Routes>();

        app.WaitForAssertion(() => Assert.Contains("Reintentar", app.Markup, StringComparison.Ordinal));
        Assert.Equal(3, app.FindAll(".theme-picker input").Count);
    }

    [Fact]
    public void The_address_it_had_as_mis_dispositivos_goes_on_to_it()
    {
        Api.Answer("api/me/devices", new List<DeviceResponse>());
        Services.GetRequiredService<NavigationManager>().NavigateTo("/devices");

        var app = Render<Routes>();

        app.WaitForAssertion(() => Assert.Equal("Mi perfil", app.Find("h1").TextContent));
        Assert.Equal("/profile", new Uri(Services.GetRequiredService<NavigationManager>().Uri).AbsolutePath);
        Assert.Equal("Mi perfil", app.Find(".shell-sidebar nav a[aria-current='page']").TextContent.Trim());
    }

    [Fact]
    public void A_colour_refused_says_to_pick_one_of_these()
    {
        Api.Answer("api/me/devices", new List<DeviceResponse> { Device("Mi portátil", Member.DeviceId) });
        Api.Raw("api/me/color", HttpStatusCode.BadRequest, FakeApi.Problem("color"), "PUT");
        Services.GetRequiredService<NavigationManager>().NavigateTo("/profile");
        var app = Render<Routes>();
        app.WaitForAssertion(() => Assert.NotEmpty(app.FindAll(".device-my-color input")));

        app.Find(".device-my-color input[aria-label=Fucsia]").Change("#FF7FA8");

        app.WaitForAssertion(() => Assert.Contains("Elige uno de estos colores.", app.Markup, StringComparison.Ordinal));
        Assert.Equal("Lila", app.Find(".device-my-color .swatch.chosen input").GetAttribute("aria-label")); // still the one saved
    }

    [Theory]
    [InlineData(true)] // the family's names can't be read
    [InlineData(false)] // they can, but without the member signed in
    public void Without_my_colour_the_screen_offers_to_retry(bool namesFail)
    {
        Api.Answer("api/me/devices", new List<DeviceResponse> { Device("Mi portátil", Member.DeviceId) });
        if (namesFail)
        {
            Api.Respond("api/members/names", HttpStatusCode.InternalServerError);
        }
        else
        {
            Api.Answer("api/members/names", new List<FamilyMemberResponse> { new(Guid.CreateVersion7(), "Luis", true, "#5BD46A") });
        }

        Services.GetRequiredService<NavigationManager>().NavigateTo("/profile");
        var app = Render<Routes>();

        app.WaitForAssertion(() => Assert.Contains("No se pudieron cargar tu color y tus dispositivos", app.Markup, StringComparison.Ordinal));
        Assert.Contains(app.FindAll("button"), b => b.TextContent.Contains("Reintentar", StringComparison.Ordinal));
        Assert.Empty(app.FindAll(".device-my-color"));
    }

    [Fact]
    public void A_colour_picked_while_another_saves_is_sent_after_it_and_the_swatches_stay_usable()
    {
        Api.Answer("api/me/devices", new List<DeviceResponse> { Device("Mi portátil", Member.DeviceId) });
        var first = Api.Hold("api/me/color", "PUT");
        Api.Respond("api/me/color", HttpStatusCode.NoContent, "PUT");
        Services.GetRequiredService<NavigationManager>().NavigateTo("/profile");
        var app = Render<Routes>();
        app.WaitForAssertion(() => Assert.NotEmpty(app.FindAll(".device-my-color input")));

        app.Find(".device-my-color input[aria-label=Fucsia]").Change("#FF7FA8");
        app.WaitForAssertion(() => Assert.True(app.Find("button[aria-label='Actualizar']").HasAttribute("disabled"))); // saving
        Assert.All(app.FindAll(".device-my-color input"), i => Assert.False(i.HasAttribute("disabled"))); // the keyboard keeps its place
        app.Find(".device-my-color input[aria-label=Azul]").Change("#7FB2FF");
        app.Find(".device-my-color input[aria-label=Menta]").Change("#6FD6A8"); // the last one picked
        Assert.Single(Api.To("api/me/color", "PUT"));

        first.SetResult();

        app.WaitForAssertion(() => Assert.Equal(2, Api.To("api/me/color", "PUT").Count()));
        Assert.Equal(["#FF7FA8", "#6FD6A8"], Api.To("api/me/color", "PUT").Select(r => Api.Body<MemberColorRequest>(r).Color));
    }

    [Fact]
    public void A_pick_that_fails_while_another_waits_says_so_and_the_waiting_one_is_still_sent()
    {
        Api.Answer("api/me/devices", new List<DeviceResponse> { Device("Mi portátil", Member.DeviceId) });
        var first = Api.Hold("api/me/color", "PUT");
        Api.Respond("api/me/color", HttpStatusCode.NoContent, "PUT");
        Api.FailOnce("api/me/color", HttpStatusCode.InternalServerError, "PUT");
        Services.GetRequiredService<NavigationManager>().NavigateTo("/profile");
        var app = Render<Routes>();
        app.WaitForAssertion(() => Assert.NotEmpty(app.FindAll(".device-my-color input")));

        app.Find(".device-my-color input[aria-label=Fucsia]").Change("#FF7FA8"); // fails
        app.Find(".device-my-color input[aria-label=Menta]").Change("#6FD6A8"); // waits its turn
        first.SetResult();

        app.WaitForAssertion(() => Assert.Equal(2, Api.To("api/me/color", "PUT").Count()));
        Assert.Equal("#6FD6A8", Api.Body<MemberColorRequest>(Api.To("api/me/color", "PUT").Last()).Color);
        Assert.Contains("No se pudo guardar tu color.", app.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void My_devices_lists_them_and_marks_this_one()
    {
        Api.Answer("api/me/devices", new List<DeviceResponse>
        {
            Device("Mi portátil", Member.DeviceId),
            Device("Teléfono viejo") with { RevokedAt = Now, RevokedReason = RevocationReason.Idle },
        });
        Services.GetRequiredService<NavigationManager>().NavigateTo("/profile");

        var app = Render<Routes>();

        app.WaitForAssertion(() => Assert.Single(app.FindAll(".device"))); // the revoked one folded
        Assert.Equal("Mi perfil", app.Find("h1").TextContent);
        Assert.Equal("Ana", app.Find(".screen-subtitle").TextContent);
        Assert.Contains("Este dispositivo", app.Find(".device.this").TextContent, StringComparison.Ordinal);
        Assert.DoesNotContain("Revocar", app.Markup, StringComparison.Ordinal); // only an admin, from Familia

        var toggle = app.Find(".device-revoked-toggle");
        Assert.Equal(("Revocados (1)", "false"), (toggle.TextContent.Trim(), toggle.GetAttribute("aria-expanded")));
        toggle.Click();

        Assert.Equal(2, app.FindAll(".device").Count);
        Assert.Equal("true", app.Find(".device-revoked-toggle").GetAttribute("aria-expanded"));
        var revoked = app.Find(".device.revoked");
        Assert.Contains("Vencido tras 90 días sin uso", revoked.TextContent, StringComparison.Ordinal);
        Assert.Equal(["Android", "Revocado"], revoked.QuerySelectorAll(".tag").Select(t => t.TextContent));
        app.Find(".device-revoked-toggle").Click();
        Assert.Single(app.FindAll(".device")); // folded again
    }

    [Fact]
    public async Task My_devices_reload_when_the_app_returns_and_with_actualizar_keeping_the_list_if_a_reload_fails()
    {
        Api.Answer("api/me/devices", new List<DeviceResponse> { Device("Mi portátil", Member.DeviceId) });
        Services.GetRequiredService<NavigationManager>().NavigateTo("/profile");
        var app = Render<Routes>();
        app.WaitForAssertion(() => Assert.Single(app.FindAll(".device")));

        await app.InvokeAsync(() => Services.GetRequiredService<AppFocus>().OnReturned());
        app.WaitForAssertion(() => Assert.Equal(2, Api.To("api/me/devices").Count()));
        Api.Respond("api/me/devices", HttpStatusCode.InternalServerError);
        app.Find("button[aria-label='Actualizar']").Click();

        app.WaitForAssertion(() => Assert.Contains("No se pudo actualizar la lista", app.Markup, StringComparison.Ordinal));
        Assert.Single(app.FindAll(".device")); // what was shown stays
    }

    [Fact]
    public void While_my_devices_load_it_says_so()
    {
        var release = Api.Hold("api/me/devices");
        Api.Answer("api/me/devices", new List<DeviceResponse>());
        Services.GetRequiredService<NavigationManager>().NavigateTo("/profile");

        var app = Render<Routes>();

        app.WaitForAssertion(() => Assert.Equal("Mi perfil", app.Find("h1").TextContent));
        Assert.NotNull(app.Find("[aria-label='Cargando']"));
        release.SetResult();
        app.WaitForAssertion(() => Assert.Contains("Sin dispositivos vinculados", app.Markup, StringComparison.Ordinal));
    }

    [Fact]
    public void My_devices_that_cannot_be_loaded_offer_to_retry()
    {
        Api.Respond("api/me/devices", HttpStatusCode.InternalServerError);
        Services.GetRequiredService<NavigationManager>().NavigateTo("/profile");
        var app = Render<Routes>();
        app.WaitForAssertion(() => Assert.Contains("No se pudieron cargar tu color y tus dispositivos", app.Markup, StringComparison.Ordinal));

        Api.Answer("api/me/devices", new List<DeviceResponse>());
        app.FindAll("button").Single(b => b.TextContent.Contains("Reintentar", StringComparison.Ordinal)).Click();

        app.WaitForAssertion(() => Assert.Contains("Sin dispositivos vinculados", app.Markup, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(MemberRole.Member, "Pide a quien administra el presupuesto que lo revoque")]
    [InlineData(MemberRole.Admin, "Revócalo desde")]
    public void My_devices_says_who_can_revoke_a_lost_one(MemberRole role, string text)
    {
        Api.Answer("api/me", Member with { Role = role });
        Api.Answer("api/me/devices", new List<DeviceResponse> { Device("Mi portátil", Member.DeviceId) });
        Services.GetRequiredService<NavigationManager>().NavigateTo("/profile");

        var app = Render<Routes>();

        app.WaitForAssertion(() => Assert.Contains(text, app.Markup, StringComparison.Ordinal));
    }
}
