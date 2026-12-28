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
        Services.AddSingleton(new Releases(Clock, _github));
    }

    [Fact]
    public void A_newer_release_is_offered()
    {
        AnApp();
        _github.Raw(Latest, HttpStatusCode.OK, Release());

        var bar = Render<UpdateBar>();

        bar.WaitForAssertion(() => Assert.Equal("Hay una versión nueva (0.2.0).", bar.Find(".update-bar-text").TextContent));
        var web = new AngleSharp.Html.Parser.HtmlParser().ParseDocument(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Web", "index.html")));
        bar.Find(".update-bar-icon").OuterHtml.MarkupMatches(web.QuerySelector("#update-bar .update-bar-icon")!.OuterHtml); // the web app's bar, the same look (#127)
        Assert.Equal("Actualizar", bar.Find(".update-bar button").TextContent);
        Assert.Equal("status", bar.Find(".update-bar").GetAttribute("role"));
    }

    [Fact]
    public void The_installed_version_shows_no_bar()
    {
        AnApp();
        _installer.InstalledVersion = "0.2.0";
        _github.Raw(Latest, HttpStatusCode.OK, Release());

        var bar = Render<UpdateBar>();

        bar.WaitForAssertion(() => Assert.Single(_github.Requests));
        Assert.Empty(bar.FindAll(".update-bar"));
    }

    [Fact]
    public void Updating_downloads_the_apk_and_opens_the_installer()
    {
        AnApp();
        _github.Raw(Latest, HttpStatusCode.OK, Release());
        _github.Raw(Apk, HttpStatusCode.OK, "the APK");
        var bar = Render<UpdateBar>();

        bar.WaitForAssertion(() => bar.Find(".update-bar button").Click());

        bar.WaitForAssertion(() => Assert.Equal("the APK", Assert.Single(_installer.Installed)));
        // If the _installer is closed without installing, the bar still offers it.
        Assert.Equal("Hay una versión nueva (0.2.0).", bar.Find(".update-bar-text").TextContent);
        Assert.NotNull(bar.Find(".update-bar button"));
    }

    [Fact]
    public void While_it_downloads_it_says_so_and_offers_no_second_tap()
    {
        AnApp();
        _github.Raw(Latest, HttpStatusCode.OK, Release());
        _github.Raw(Apk, HttpStatusCode.OK, "the APK");
        var held = _github.Hold(Apk);
        var bar = Render<UpdateBar>();

        bar.WaitForAssertion(() => bar.Find(".update-bar button").Click());

        bar.WaitForAssertion(() => Assert.Equal("Descargando la versión nueva…", bar.Find(".update-bar-text").TextContent));
        Assert.Empty(bar.FindAll(".update-bar button"));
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

        bar.WaitForAssertion(() => bar.Find(".update-bar button").Click());

        Assert.Equal(1, _installer.Asked);
        Assert.Equal("Permite que Teddy instale apps y vuelve a tocar «Actualizar».", bar.Find(".update-bar-text").TextContent);
        Assert.Single(_github.Requests); // the check only
        Assert.NotNull(bar.Find(".update-bar button"));
    }

    [Fact]
    public void A_failed_download_says_so_and_can_be_tried_again()
    {
        AnApp();
        _github.Raw(Latest, HttpStatusCode.OK, Release());
        _github.FailOnce(Apk, HttpStatusCode.InternalServerError);
        _github.Raw(Apk, HttpStatusCode.OK, "the APK");
        var bar = Render<UpdateBar>();

        bar.WaitForAssertion(() => bar.Find(".update-bar button").Click());

        bar.WaitForAssertion(() => Assert.Equal("No se pudo descargar la versión nueva. Inténtalo de nuevo.", bar.Find(".update-bar-text").TextContent));
        bar.Find(".update-bar button").Click();
        bar.WaitForAssertion(() => Assert.Single(_installer.Installed));
    }

    [Fact]
    public void A_download_too_slow_says_so()
    {
        AnApp();
        _github.Raw(Latest, HttpStatusCode.OK, Release());
        _github.TimesOut(Apk);
        var bar = Render<UpdateBar>();

        bar.WaitForAssertion(() => bar.Find(".update-bar button").Click());

        bar.WaitForAssertion(() => Assert.Equal("No se pudo descargar la versión nueva. Inténtalo de nuevo.", bar.Find(".update-bar-text").TextContent));
    }

    [Fact]
    public void A_phone_that_cant_store_it_says_so()
    {
        AnApp();
        _installer.Fails = new IOException("No space left on device");
        _github.Raw(Latest, HttpStatusCode.OK, Release());
        _github.Raw(Apk, HttpStatusCode.OK, "the APK");
        var bar = Render<UpdateBar>();

        bar.WaitForAssertion(() => bar.Find(".update-bar button").Click());

        bar.WaitForAssertion(() => Assert.Equal("No se pudo descargar la versión nueva. Inténtalo de nuevo.", bar.Find(".update-bar-text").TextContent));
    }

    [Fact]
    public void A_download_that_isnt_this_app_says_so()
    {
        AnApp();
        _installer.Fails = new InvalidDataException("Not Teddy");
        _github.Raw(Latest, HttpStatusCode.OK, Release());
        _github.Raw(Apk, HttpStatusCode.OK, "the APK");
        var bar = Render<UpdateBar>();

        bar.WaitForAssertion(() => bar.Find(".update-bar button").Click());

        bar.WaitForAssertion(() => Assert.Equal("No se pudo instalar: no coincide con la app instalada.", bar.Find(".update-bar-text").TextContent));
        Assert.NotNull(bar.Find(".update-bar button"));
    }

    [Fact]
    public async Task Closing_the_app_stops_the_check()
    {
        AnApp();
        _github.Raw(Latest, HttpStatusCode.OK, Release());
        _github.Hold(Latest);
        var bar = Render<UpdateBar>();
        bar.WaitForAssertion(() => Assert.Single(_github.Requests));

        await DisposeComponentsAsync();

        bar.WaitForAssertion(() => Assert.Equal([Latest], _github.Cancelled));
    }

    [Fact]
    public async Task Closing_the_app_stops_a_download_and_installs_nothing()
    {
        AnApp();
        _github.Raw(Latest, HttpStatusCode.OK, Release());
        _github.Raw(Apk, HttpStatusCode.OK, "the APK");
        _github.Hold(Apk);
        var bar = Render<UpdateBar>();
        bar.WaitForAssertion(() => bar.Find(".update-bar button").Click());
        bar.WaitForAssertion(() => Assert.Equal(2, _github.Requests.Count));

        await DisposeComponentsAsync();

        bar.WaitForAssertion(() => Assert.Equal([Apk], _github.Cancelled));
        Assert.Empty(_installer.Installed);
    }

    [Fact]
    public async Task An_unexpected_failure_is_not_hidden_as_a_failed_download()
    {
        AnApp();
        _installer.Fails = new InvalidOperationException("A bug");
        _github.Raw(Latest, HttpStatusCode.OK, Release());
        _github.Raw(Apk, HttpStatusCode.OK, "the APK");
        var bar = Render<UpdateBar>();
        bar.WaitForAssertion(() => bar.Find(".update-bar button"));

        // It reaches the app's unexpected-error bar, as any bug does.
        await Assert.ThrowsAsync<InvalidOperationException>(() => bar.Find(".update-bar button").ClickAsync(new()));
    }
}
