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
    public async Task Github_failing_before_it_answers_offers_nothing()
    {
        _github.TimesOut(Latest);

        Assert.Null(await Releases.NewerThanAsync("0.1.0", CancellationToken.None));
    }

    [Fact(Timeout = 5000)] // well under the client's own 30 s: the limit under test is what ends it
    public async Task The_check_gives_up_on_a_github_that_doesnt_answer()
    {
        _github.Raw(Latest, HttpStatusCode.OK, Release());
        _github.Hold(Latest); // never answers

        Assert.Null(await new Releases(_github, checkTimeout: TimeSpan.FromMilliseconds(50)).NewerThanAsync("0.1.0", Xunit.TestContext.Current.CancellationToken));
        Assert.Equal([Latest], _github.Cancelled);
    }

    private static AppRelease Newer => new(new Version(0, 2, 0), new Uri(Download));

    private static string Apk => Download["https://github.com/".Length..];

    [Fact]
    public async Task Installing_downloads_the_apk_into_the_installers_file_then_installs_it()
    {
        _github.Raw(Apk, HttpStatusCode.OK, "the APK");
        var installer = new FakeInstaller();

        await Releases.InstallAsync(Newer, installer, CancellationToken.None);

        Assert.Equal(new Uri(Download), Assert.Single(_github.Requests).RequestUri);
        Assert.Equal("the APK", Assert.Single(installer.Installed));
    }

    [Fact]
    public async Task A_failed_download_installs_nothing()
    {
        _github.Respond(Apk, HttpStatusCode.NotFound);
        var installer = new FakeInstaller();

        await Assert.ThrowsAsync<HttpRequestException>(() => Releases.InstallAsync(Newer, installer, CancellationToken.None));
        Assert.Null(installer.Downloaded);
        Assert.Empty(installer.Installed);
    }

    [Fact(Timeout = 5000)] // well under the client's own 30 s: the limit under test is what ends it
    public async Task A_download_that_stalls_fails_and_installs_nothing()
    {
        _github.Content(Apk, () => new StreamContent(new StallingStream("the A"u8.ToArray())));
        var installer = new FakeInstaller();

        await Assert.ThrowsAsync<IOException>(() =>
            new Releases(_github, stallTimeout: TimeSpan.FromMilliseconds(50)).InstallAsync(Newer, installer, Xunit.TestContext.Current.CancellationToken));
        Assert.Equal("the A", installer.Downloaded); // what had arrived; the next try writes over it
        Assert.Empty(installer.Installed);
    }

    [Fact(Timeout = 5000)] // well under the client's own 30 s: the limit under test is what ends it
    public async Task A_download_given_up_on_is_cancelled_not_a_failure()
    {
        _github.Content(Apk, () => new StreamContent(new StallingStream("the A"u8.ToArray())));
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Xunit.TestContext.Current.CancellationToken);
        stop.CancelAfter(TimeSpan.FromMilliseconds(50));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Releases.InstallAsync(Newer, new FakeInstaller(), stop.Token));
    }

    [Fact]
    public async Task A_download_that_says_it_is_too_big_is_refused_before_it_is_written()
    {
        _github.Raw(Apk, HttpStatusCode.OK, "the APK"); // 7 bytes, more than the cap
        var installer = new FakeInstaller();

        await Assert.ThrowsAsync<IOException>(() => new Releases(_github, maxApk: 6).InstallAsync(Newer, installer, CancellationToken.None));
        Assert.Null(installer.Downloaded);
    }

    [Fact]
    public async Task A_download_that_grows_past_the_cap_is_stopped()
    {
        _github.Content(Apk, () => new StreamContent(new StallingStream("APK"u8.ToArray(), endless: true))); // no length given
        var installer = new FakeInstaller();

        await Assert.ThrowsAsync<IOException>(() => new Releases(_github, maxApk: 1000).InstallAsync(Newer, installer, CancellationToken.None));
        Assert.Empty(installer.Installed);
        Assert.True(installer.Downloaded!.Length <= 1000);
    }

    [Fact]
    public void The_cap_is_far_above_the_apps_apk()
    {
        Assert.Equal(200L * 1024 * 1024, Releases.MaxApk);
    }
}
