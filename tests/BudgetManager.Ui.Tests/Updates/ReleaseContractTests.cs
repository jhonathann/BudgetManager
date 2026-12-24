using System.Net;
using System.Text.RegularExpressions;
using BudgetManager.Ui.Updates;
using Microsoft.Extensions.Time.Testing;

namespace BudgetManager.Ui.Tests.Updates;

/// <summary>
/// The release workflow and every installed app agree on how a release looks (D33): its tag, vX.Y.Z, and its APK,
/// teddy-X.Y.Z.apk. An installed app can't change, so a rename on the workflow's side would stop every update.
/// </summary>
public sealed partial class ReleaseContractTests : IDisposable
{
    private static readonly string Workflow = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Android", "release.yml"));

    private readonly FakeApi _github = new();

    public void Dispose() => _github.Dispose();

    [Fact]
    public void The_workflow_takes_the_version_from_a_vX_Y_Z_tag_to_the_published_apk()
    {
        Assert.Contains("""=~ ^v([0-9]|[1-9][0-9]{0,3})\.([0-9]|[1-9][0-9])\.([0-9]|[1-9][0-9])$ ]]""", Workflow, StringComparison.Ordinal);
        Assert.Contains("echo \"name=${TAG#v}\" >> \"$GITHUB_OUTPUT\"", Workflow, StringComparison.Ordinal);
        Assert.Contains("name: ${{ steps.version.outputs.name }}", Workflow, StringComparison.Ordinal); // the build's output
        Assert.Contains("VERSION_NAME: ${{ needs.build.outputs.name }}", Workflow, StringComparison.Ordinal); // where it publishes
    }

    [Fact]
    public async Task A_release_named_as_the_workflow_names_it_is_offered()
    {
        // The APK's name exactly as the workflow writes it, for tag v1.2.3 (its version is the tag without the v).
        var name = ApkName().Match(Workflow);
        Assert.True(name.Success, "The workflow names its APK apk=\"…$VERSION_NAME…\".");
        const string tag = "v1.2.3";
        var apk = name.Groups["before"].Value + tag[1..] + name.Groups["after"].Value;
        var download = $"https://github.com/{Releases.Repository}/releases/download/{tag}/{apk}";
        _github.Raw(ReleasesTests.Latest, HttpStatusCode.OK, ReleasesTests.Release(tag, $$"""[{"name":"{{apk}}","browser_download_url":"{{download}}"}]"""));

        var release = await new Releases(new FakeTimeProvider(), _github).NewerThanAsync("1.2.2", CancellationToken.None);

        Assert.Equal(new AppRelease(new Version(1, 2, 3), new Uri(download)), release);
    }

    [GeneratedRegex("""apk="(?<before>[^"$]*)\$VERSION_NAME(?<after>[^"]*)"\r?\n""")]
    private static partial Regex ApkName();
}
