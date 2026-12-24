using System.Net;
using BudgetManager.Ui.Updates;

namespace BudgetManager.Ui.Tests.Updates;

public sealed class ReleasesTests : IDisposable
{
    internal const string Latest = "repos/jhonathann/BudgetManager/releases/latest";

    internal const string Download = "https://github.com/jhonathann/BudgetManager/releases/download/v0.2.0/teddy-0.2.0.apk";

    private readonly FakeApi _github = new();

    /// <summary>GitHub's answer for the newest release: its tag, and its assets (a name and a download each).</summary>
    internal static string Release(string tag = "v0.2.0", string assets = $$"""[{"name":"teddy-0.2.0.apk","browser_download_url":"{{Download}}"}]""") =>
        $$"""{"tag_name":"{{tag}}","name":"Teddy","assets":{{assets}}}""";

    private Releases Releases => new(_github);

    public void Dispose() => _github.Dispose();

    [Fact]
    public async Task A_newer_release_is_offered_with_its_apk()
    {
        _github.Raw(Latest, HttpStatusCode.OK, Release());

        var release = await Releases.NewerThanAsync("0.1.0", CancellationToken.None);

        Assert.Equal(new AppRelease(new Version(0, 2, 0), new Uri(Download)), release);
    }

    [Fact]
    public async Task It_asks_githubs_api_for_the_newest_release_with_the_apps_name()
    {
        _github.Raw(Latest, HttpStatusCode.OK, Release());

        await Releases.NewerThanAsync("0.1.0", CancellationToken.None);

        var request = Assert.Single(_github.Requests);
        Assert.Equal(new Uri("https://api.github.com/" + Latest), request.RequestUri);
        Assert.Equal("Teddy", request.Headers.UserAgent.ToString());
        Assert.Equal("application/vnd.github+json", request.Headers.Accept.ToString());
    }

    [Theory]
    [InlineData("0.2.0")] // the installed one
    [InlineData("0.3.0")] // already newer (a build from the developer's machine)
    public async Task A_release_that_isnt_newer_is_not_offered(string installed)
    {
        _github.Raw(Latest, HttpStatusCode.OK, Release());

        Assert.Null(await Releases.NewerThanAsync(installed, CancellationToken.None));
    }

    [Fact]
    public async Task Versions_compare_as_numbers()
    {
        _github.Raw(Latest, HttpStatusCode.OK, Release("v0.10.0", $$"""[{"name":"teddy-0.10.0.apk","browser_download_url":"{{Download}}"}]"""));

        Assert.Equal(new Version(0, 10, 0), (await Releases.NewerThanAsync("0.9.0", CancellationToken.None))?.Version);
    }

    [Theory]
    [InlineData("0.2.0")] // no v
    [InlineData("v0.2")]
    [InlineData("v0.2.0.1")]
    [InlineData("vlatest")]
    [InlineData("")]
    public async Task A_tag_that_isnt_vX_Y_Z_is_not_offered(string tag)
    {
        _github.Raw(Latest, HttpStatusCode.OK, Release(tag, $$"""[{"name":"teddy-{{tag.TrimStart('v')}}.apk","browser_download_url":"{{Download}}"}]"""));

        Assert.Null(await Releases.NewerThanAsync("0.1.0", CancellationToken.None));
    }

    [Theory]
    [InlineData("dev")]
    [InlineData("1.0")]
    [InlineData("1.0.0.0")]
    public async Task An_installed_version_that_isnt_X_Y_Z_looks_for_nothing(string installed)
    {
        Assert.Null(await Releases.NewerThanAsync(installed, CancellationToken.None));
        Assert.Empty(_github.Requests);
    }

    [Theory]
    [InlineData("""[{"name":"teddy-0.2.1.apk","browser_download_url":"https://github.com/jhonathann/BudgetManager/releases/download/v0.2.0/teddy-0.2.1.apk"}]""")] // another version's
    [InlineData("""[{"name":"teddy-0.2.0.apk","browser_download_url":"https://example.com/jhonathann/BudgetManager/releases/download/v0.2.0/teddy-0.2.0.apk"}]""")] // another site
    [InlineData("""[{"name":"teddy-0.2.0.apk","browser_download_url":"https://github.com/someone/BudgetManager/releases/download/v0.2.0/teddy-0.2.0.apk"}]""")] // another repository
    [InlineData("""[{"name":"teddy-0.2.0.apk","browser_download_url":"https://github.com/jhonathann/BudgetManager/releases/download/../../../../someone/x/releases/download/a.apk"}]""")] // out of it
    [InlineData("""[{"name":"teddy-0.2.0.apk","browser_download_url":"http://github.com/jhonathann/BudgetManager/releases/download/v0.2.0/teddy-0.2.0.apk"}]""")] // not HTTPS
    [InlineData("""[{"name":"teddy-0.2.0.apk","browser_download_url":"not a link"}]""")]
    [InlineData("""[{"name":"teddy-0.2.0.apk"}]""")]
    [InlineData("""[null]""")]
    [InlineData("""[]""")]
    [InlineData("""null""")]
    public async Task Without_its_apk_from_this_repositorys_downloads_a_release_is_not_offered(string assets)
    {
        _github.Raw(Latest, HttpStatusCode.OK, Release(assets: assets));

        Assert.Null(await Releases.NewerThanAsync("0.1.0", CancellationToken.None));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("not json")]
    [InlineData("""{"tag_name":null}""")]
    public async Task An_answer_that_isnt_a_release_offers_nothing(string body)
    {
        _github.Raw(Latest, HttpStatusCode.OK, body);

        Assert.Null(await Releases.NewerThanAsync("0.1.0", CancellationToken.None));
    }

    [Fact]
    public async Task No_release_yet_offers_nothing()
    {
        _github.Respond(Latest, HttpStatusCode.NotFound);

        Assert.Null(await Releases.NewerThanAsync("0.1.0", CancellationToken.None));
    }

    [Fact]
    public async Task Github_out_of_reach_offers_nothing()
    {
        _github.Unreachable(Latest);

        Assert.Null(await Releases.NewerThanAsync("0.1.0", CancellationToken.None));
    }

    [Fact]
    public async Task Github_too_slow_offers_nothing()
    {
        _github.TimesOut(Latest);

        Assert.Null(await Releases.NewerThanAsync("0.1.0", CancellationToken.None));
    }

    [Fact]
    public async Task Installing_downloads_the_apk_and_hands_it_to_the_installer()
    {
        _github.Raw(Download["https://github.com/".Length..], HttpStatusCode.OK, "the APK");
        var installer = new FakeInstaller();

        await Releases.InstallAsync(new AppRelease(new Version(0, 2, 0), new Uri(Download)), installer, CancellationToken.None);

        Assert.Equal(new Uri(Download), Assert.Single(_github.Requests).RequestUri);
        Assert.Equal("the APK", Assert.Single(installer.Installed));
    }

    [Fact]
    public async Task A_failed_download_installs_nothing()
    {
        _github.Respond(Download["https://github.com/".Length..], HttpStatusCode.NotFound);
        var installer = new FakeInstaller();

        await Assert.ThrowsAsync<HttpRequestException>(() =>
            Releases.InstallAsync(new AppRelease(new Version(0, 2, 0), new Uri(Download)), installer, CancellationToken.None));
        Assert.Empty(installer.Installed);
    }
}
