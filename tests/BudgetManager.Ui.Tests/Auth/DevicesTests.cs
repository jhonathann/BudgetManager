using System.Net;
using BudgetManager.Contracts.Auth;
using BudgetManager.Domain.Members;
using BudgetManager.Ui.Auth;
using BudgetManager.Ui.Shell;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace BudgetManager.Ui.Tests.Auth;

public class DevicesTests : UiTestContext
{
    [Fact]
    public void My_devices_lists_them_and_marks_this_one()
    {
        Api.Answer("api/me/devices", new List<DeviceResponse>
        {
            Device("Mi portátil", Member.DeviceId),
            Device("Teléfono viejo") with { RevokedAt = Now, RevokedReason = RevocationReason.Idle },
        });
        Services.GetRequiredService<NavigationManager>().NavigateTo("/devices");

        var app = Render<Routes>();

        app.WaitForAssertion(() => Assert.Equal(2, app.FindAll(".device").Count));
        Assert.Equal("Mis dispositivos", app.Find("h1").TextContent);
        Assert.Contains("Este dispositivo", app.FindAll(".device")[0].TextContent, StringComparison.Ordinal);
        Assert.Contains("Vencido tras 90 días sin uso", app.FindAll(".device")[1].TextContent, StringComparison.Ordinal);
        Assert.DoesNotContain("Revocar", app.Markup, StringComparison.Ordinal); // only an admin, from Familia
    }

    [Fact]
    public void While_my_devices_load_it_says_so()
    {
        var release = Api.Hold("api/me/devices");
        Api.Answer("api/me/devices", new List<DeviceResponse>());
        Services.GetRequiredService<NavigationManager>().NavigateTo("/devices");

        var app = Render<Routes>();

        app.WaitForAssertion(() => Assert.Equal("Mis dispositivos", app.Find("h1").TextContent));
        Assert.NotNull(app.Find("[aria-label='Cargando']"));
        release.SetResult();
        app.WaitForAssertion(() => Assert.Contains("Sin dispositivos vinculados", app.Markup, StringComparison.Ordinal));
    }

    [Fact]
    public void My_devices_that_cannot_be_loaded_offer_to_retry()
    {
        Api.Fail("api/me/devices", HttpStatusCode.InternalServerError);
        Services.GetRequiredService<NavigationManager>().NavigateTo("/devices");
        var app = Render<Routes>();
        app.WaitForAssertion(() => Assert.Contains("No se pudieron cargar tus dispositivos", app.Markup, StringComparison.Ordinal));

        Api.Answer("api/me/devices", new List<DeviceResponse>());
        app.FindAll("button").Single(b => b.TextContent.Contains("Reintentar", StringComparison.Ordinal)).Click();

        app.WaitForAssertion(() => Assert.Contains("Sin dispositivos vinculados", app.Markup, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(RevocationReason.TokenReuse, "Bloqueado por seguridad")]
    [InlineData(RevocationReason.Admin, "Revocado por un administrador")]
    [InlineData(RevocationReason.Idle, "Vencido tras 90 días sin uso")]
    [InlineData(RevocationReason.SignedOut, "Cerró sesión")]
    public void A_revoked_device_says_why(RevocationReason reason, string text)
    {
        var list = Render<DeviceList>(p => p
            .Add(l => l.Devices, [Device("Teléfono") with { RevokedAt = Now, RevokedReason = reason }])
            .Add(l => l.ThisDeviceId, Guid.Empty)
            .Add(l => l.Zone, TimeZoneInfo.Utc));

        Assert.Contains(text, list.Markup, StringComparison.Ordinal);
        Assert.Contains("(13 dic 2026, 3:00 p. m.)", Spaces(list.Markup), StringComparison.Ordinal);
    }

    [Fact]
    public void A_repeated_sign_in_is_pointed_out_and_a_device_never_used_says_nothing_about_use()
    {
        var list = Render<DeviceList>(p => p
            .Add(l => l.Devices, [Device("Teléfono") with { LastSeenAt = null, RepeatedSignInAt = Now, Platform = DevicePlatform.Web }])
            .Add(l => l.ThisDeviceId, Guid.Empty)
            .Add(l => l.Zone, TimeZoneInfo.Utc));

        Assert.Contains("Inició sesión dos veces con el mismo acceso", list.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("usado por última vez", list.Markup, StringComparison.Ordinal);
        Assert.Contains("Navegador", list.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void Labels_name_roles_and_platforms_in_spanish()
    {
        Assert.Equal(("Administrador", "Miembro"), (Labels.Role(MemberRole.Admin), Labels.Role(MemberRole.Member)));
        Assert.Equal(("Android", "Navegador"), (Labels.Platform(DevicePlatform.Android), Labels.Platform(DevicePlatform.Web)));
        Assert.Equal("10:00 a. m.", Spaces(Labels.Time(Now, TimeZoneInfo.CreateCustomTimeZone("Bogota", TimeSpan.FromHours(-5), "Bogota", "Bogota"))));
    }

    [Fact]
    public void The_menu_shows_familia_only_to_an_admin()
    {
        var member = Render<Routes>();
        member.WaitForAssertion(() => Assert.Contains("Mis dispositivos", member.Markup, StringComparison.Ordinal));
        Assert.DoesNotContain("Familia", member.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void The_menu_shows_familia_to_an_admin()
    {
        Api.Answer("api/me", Member with { Role = MemberRole.Admin });

        var admin = Render<Routes>();

        admin.WaitForAssertion(() => Assert.Contains("Familia", admin.Markup, StringComparison.Ordinal));
    }

    /// <summary>Spanish times use non-breaking spaces ("a.\u202Fm."); these assertions compare plain ones.</summary>
    private static string Spaces(string text) => text.Replace('\u00A0', ' ').Replace('\u202F', ' ');

    private static DeviceResponse Device(string name, Guid? id = null) =>
        new(id ?? Guid.CreateVersion7(), name, DevicePlatform.Android, Now.AddDays(-3), Now.AddHours(-1), null, null, null, null);
}
