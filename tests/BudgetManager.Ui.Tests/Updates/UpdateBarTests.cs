using System.Net;
using BudgetManager.Ui.Updates;
using Microsoft.Extensions.DependencyInjection;
using static BudgetManager.Ui.Tests.Updates.ReleasesTests;

namespace BudgetManager.Ui.Tests.Updates;

public class UpdateBarTests : UiTestContext
{
    private static readonly string Apk = Download["https://github.com/".Length..];

    private readonly FakeApi _github = new();

    private readonly FakeInstaller _installer = new();

    private void AnApp()
    {
        Services.AddSingleton<IAppInstaller>(_installer);
        Services.AddSingleton(new Releases(_github));
    }

    [Fact]
    public void The_web_app_has_no_bar_and_asks_github_nothing()
    {
        Services.AddSingleton(new Releases(_github)); // even with releases at hand: no _installer, no bar

        var bar = Render<UpdateBar>();

        Assert.Empty(bar.FindAll(".app-update-bar"));
        Assert.Empty(_github.Requests);
    }

    [Fact]
    public void A_newer_release_is_offered()
    {
        AnApp();
        _github.Raw(Latest, HttpStatusCode.OK, Release());

        var bar = Render<UpdateBar>();

        bar.WaitForAssertion(() => Assert.Equal("Hay una versión nueva (0.2.0).", bar.Find(".app-update-bar span").TextContent));
        Assert.Equal("Actualizar", bar.Find(".app-update-bar button").TextContent);
        Assert.Equal("status", bar.Find(".app-update-bar").GetAttribute("role"));
    }

    [Fact]
    public void The_installed_version_shows_no_bar()
    {
        AnApp();
        _installer.InstalledVersion = "0.2.0";
        _github.Raw(Latest, HttpStatusCode.OK, Release());

        var bar = Render<UpdateBar>();

        bar.WaitForAssertion(() => Assert.Single(_github.Requests));
        Assert.Empty(bar.FindAll(".app-update-bar"));
    }

    [Fact]
    public void Updating_downloads_the_apk_and_opens_the_installer()
    {
        AnApp();
        _github.Raw(Latest, HttpStatusCode.OK, Release());
        _github.Raw(Apk, HttpStatusCode.OK, "the APK");
        var bar = Render<UpdateBar>();

        bar.WaitForAssertion(() => bar.Find(".app-update-bar button").Click());

        bar.WaitForAssertion(() => Assert.Equal("the APK", Assert.Single(_installer.Installed)));
        // If the _installer is closed without installing, the bar still offers it.
        Assert.Equal("Hay una versión nueva (0.2.0).", bar.Find(".app-update-bar span").TextContent);
        Assert.NotNull(bar.Find(".app-update-bar button"));
    }

    [Fact]
    public void While_it_downloads_it_says_so_and_offers_no_second_tap()
    {
        AnApp();
        _github.Raw(Latest, HttpStatusCode.OK, Release());
        _github.Raw(Apk, HttpStatusCode.OK, "the APK");
        var held = _github.Hold(Apk);
        var bar = Render<UpdateBar>();

        bar.WaitForAssertion(() => bar.Find(".app-update-bar button").Click());

        bar.WaitForAssertion(() => Assert.Equal("Descargando la versión nueva…", bar.Find(".app-update-bar span").TextContent));
        Assert.Empty(bar.FindAll(".app-update-bar button"));
        held.SetResult();
        bar.WaitForAssertion(() => Assert.Single(_installer.Installed));
    }

    [Fact]
    public void Without_the_phones_permission_it_asks_for_it_and_downloads_nothing()
    {
        AnApp();
        _installer.MayInstall = false;
        _github.Raw(Latest, HttpStatusCode.OK, Release());
        var bar = Render<UpdateBar>();

        bar.WaitForAssertion(() => bar.Find(".app-update-bar button").Click());

        Assert.Equal(1, _installer.Asked);
        Assert.Equal("Permite que Teddy instale apps y vuelve a tocar «Actualizar».", bar.Find(".app-update-bar span").TextContent);
        Assert.Single(_github.Requests); // the check only
        Assert.NotNull(bar.Find(".app-update-bar button"));
    }

    [Fact]
    public void A_failed_download_says_so_and_can_be_tried_again()
    {
        AnApp();
        _github.Raw(Latest, HttpStatusCode.OK, Release());
        _github.FailOnce(Apk, HttpStatusCode.InternalServerError);
        _github.Raw(Apk, HttpStatusCode.OK, "the APK");
        var bar = Render<UpdateBar>();

        bar.WaitForAssertion(() => bar.Find(".app-update-bar button").Click());

        bar.WaitForAssertion(() => Assert.Equal("No se pudo descargar la versión nueva. Inténtalo de nuevo.", bar.Find(".app-update-bar span").TextContent));
        bar.Find(".app-update-bar button").Click();
        bar.WaitForAssertion(() => Assert.Single(_installer.Installed));
    }

    [Fact]
    public void A_download_too_slow_says_so()
    {
        AnApp();
        _github.Raw(Latest, HttpStatusCode.OK, Release());
        _github.TimesOut(Apk);
        var bar = Render<UpdateBar>();

        bar.WaitForAssertion(() => bar.Find(".app-update-bar button").Click());

        bar.WaitForAssertion(() => Assert.Equal("No se pudo descargar la versión nueva. Inténtalo de nuevo.", bar.Find(".app-update-bar span").TextContent));
    }

    [Fact]
    public void A_phone_that_cant_store_it_says_so()
    {
        AnApp();
        _installer.Fails = new IOException("No space left on device");
        _github.Raw(Latest, HttpStatusCode.OK, Release());
        _github.Raw(Apk, HttpStatusCode.OK, "the APK");
        var bar = Render<UpdateBar>();

        bar.WaitForAssertion(() => bar.Find(".app-update-bar button").Click());

        bar.WaitForAssertion(() => Assert.Equal("No se pudo descargar la versión nueva. Inténtalo de nuevo.", bar.Find(".app-update-bar span").TextContent));
    }
}
