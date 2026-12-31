using System.Net;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Teddy.Contracts.Auth;
using Teddy.Domain.Members;
using Teddy.Ui.Auth;
using Teddy.Ui.Shell;

namespace Teddy.Ui.Tests.Auth;

public class DevicesTests : UiTestContext
{
    [Fact]
    public void Active_devices_come_first_and_each_shows_its_kind()
    {
        var list = Render<DeviceList>(p => p
            .Add(l => l.Devices,
            [
                Device("Viejo") with { RevokedAt = Now, RevokedReason = RevocationReason.SignedOut },
                Device("Teléfono") with { Platform = DevicePlatform.Android },
                Device("Portátil") with { Platform = DevicePlatform.Web },
            ])
            .Add(l => l.ThisDeviceId, Guid.Empty));

        Assert.Equal(["Teléfono", "Portátil"], list.FindAll(".device .device-name").Select(n => n.TextContent));
        Assert.Equal(["Android", "Navegador"], list.FindAll(".device .tag").Select(t => t.TextContent));
        var icons = list.FindAll(".device-tile svg");
        Assert.Equal(2, icons.Count); // a phone for the app, a globe for a browser
        Assert.NotEqual(icons[0].InnerHtml, icons[1].InnerHtml);
        Assert.Contains("Revocados (1)", list.Find(".device-revoked-toggle").TextContent, StringComparison.Ordinal);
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
            .Add(l => l.ThisDeviceId, Guid.Empty));
        Assert.Empty(list.FindAll(".device")); // folded under «Revocados (1)»

        list.Find(".device-revoked-toggle").Click();

        Assert.Contains(text, list.Find(".device-why").TextContent, StringComparison.Ordinal);
        Assert.Contains(" · 13 dic 2026, 3:00 p. m.", Spaces(list.Find(".device-why").TextContent), StringComparison.Ordinal);
    }

    [Fact]
    public void A_repeated_sign_in_is_pointed_out_and_a_device_never_used_says_nothing_about_use()
    {
        var list = Render<DeviceList>(p => p
            .Add(l => l.Devices, [Device("Teléfono") with { LastSeenAt = null, RepeatedSignInAt = Now, Platform = DevicePlatform.Web }])
            .Add(l => l.ThisDeviceId, Guid.Empty));

        Assert.Contains("Inició sesión dos veces con el mismo acceso", list.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("Último uso", list.Markup, StringComparison.Ordinal);
        Assert.Contains("Navegador", list.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void Labels_name_roles_and_platforms_in_spanish()
    {
        Assert.Equal(("Administrador", "Miembro"), (Labels.Role(MemberRole.Admin), Labels.Role(MemberRole.Member)));
        Assert.Equal(("Android", "Navegador"), (Labels.Platform(DevicePlatform.Android), Labels.Platform(DevicePlatform.Web)));
        Assert.Equal(("Teléfono", "Navegador"), (Labels.DefaultDeviceName(DevicePlatform.Android), Labels.DefaultDeviceName(DevicePlatform.Web)));
        Clock.SetLocalTimeZone(TimeZoneInfo.CreateCustomTimeZone("Bogota", TimeSpan.FromHours(-5), "Bogota", "Bogota"));
        Assert.Equal("10:00 a. m.", Spaces(Services.GetRequiredService<Formats>().Time(Now)));
    }

    [Fact]
    public void A_value_without_a_spanish_label_fails_loudly()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Labels.Role((MemberRole)99));
        Assert.Throws<ArgumentOutOfRangeException>(() => Labels.Platform((DevicePlatform)99));
        Assert.Throws<ArgumentOutOfRangeException>(() => Labels.DefaultDeviceName((DevicePlatform)99));
        Assert.Throws<ArgumentOutOfRangeException>(() => Labels.Revocation((RevocationReason)99));
    }

    [Fact]
    public void A_platform_without_an_icon_fails_loudly()
    {
        var refusal = Assert.Throws<ArgumentOutOfRangeException>(() => Render<DeviceList>(p => p
            .Add(l => l.Devices, [Device("Teléfono") with { Platform = (DevicePlatform)99 }])
            .Add(l => l.ThisDeviceId, Guid.Empty)));

        Assert.Contains("No icon", refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_menu_shows_familia_only_to_an_admin()
    {
        var member = Render<Routes>();
        member.WaitForAssertion(() => Assert.Contains("Mi perfil", member.Markup, StringComparison.Ordinal));
        Assert.DoesNotContain("Familia", member.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void The_menu_shows_familia_to_an_admin()
    {
        Api.Answer("api/me", Member with { Role = MemberRole.Admin });

        var admin = Render<Routes>();

        admin.WaitForAssertion(() => Assert.Contains("Familia", admin.Markup, StringComparison.Ordinal));
    }
}
