using System.Net;
using BudgetManager.Ui.Updates;

namespace BudgetManager.Ui.Tests.Updates;

/// <summary>
/// The release workflow and every installed app agree on how a release looks (D33): its tag, vX.Y.Z, and its APK,
/// teddy-X.Y.Z.apk. An installed app can't change, so a rename on the workflow's side would stop every update.
/// </summary>
public sealed class ReleaseContractTests : IDisposable
{
    private static readonly string Workflow = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Android", "release.yml"));

    private readonly FakeApi _github = new();

    public void Dispose() => _github.Dispose();

    [Fact]
    public void The_workflow_tags_and_names_its_apk_as_the_app_looks_for_them()
    {
        Assert.Contains("""=~ ^v([0-9]|[1-9][0-9]{0,3})\.([0-9]|[1-9][0-9])\.([0-9]|[1-9][0-9])$ ]]""", Workflow, StringComparison.Ordinal);
        Assert.Contains("echo \"name=${TAG#v}\" >> \"$GITHUB_OUTPUT\"", Workflow, StringComparison.Ordinal);
        Assert.Contains("apk=\"teddy-$VERSION_NAME.apk\"", Workflow, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_release_named_as_the_workflow_names_it_is_offered()
    {
        // The workflow's own names, for tag v1.2.3 (the version from the tag without its v, the APK from the version).
        const string tag = "v1.2.3";
        var apk = $"teddy-{tag[1..]}.apk";
        var download = $"https://github.com/{Releases.Repository}/releases/download/{tag}/{apk}";
        _github.Raw(ReleasesTests.Latest, HttpStatusCode.OK, ReleasesTests.Release(tag, $$"""[{"name":"{{apk}}","browser_download_url":"{{download}}"}]"""));

        var release = await new Releases(_github).NewerThanAsync("1.2.2", CancellationToken.None);

        Assert.Equal(new AppRelease(new Version(1, 2, 3), new Uri(download)), release);
    }
}
