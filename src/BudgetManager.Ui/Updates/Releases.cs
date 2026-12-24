using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using BudgetManager.Ui.Shell;

namespace BudgetManager.Ui.Updates;

/// <summary>
/// The app's releases on GitHub (D33): a version tag's signed APK, attached as <c>teddy-X.Y.Z.apk</c>. Only this
/// repository's own downloads are offered; GitHub's newest release excludes drafts and pre-releases.
/// </summary>
public sealed class Releases
{
    public const string Repository = "jhonathann/BudgetManager";

    private static readonly string Downloads = $"https://github.com/{Repository}/releases/download/";

    private static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(15);

    private readonly HttpClient _github;

    /// <summary>GitHub, through the platform's HTTP handler, or <paramref name="handler"/> (a test's).</summary>
    public Releases(HttpMessageHandler? handler = null)
    {
        // GitHub's API asks for a User-Agent: the app's name, nothing about the device. The APK is tens of MB on a
        // phone's connection: minutes, not HttpClient's default 100 seconds (the check has its own, short timeout).
        _github = handler is null ? new HttpClient() : new HttpClient(handler);
        _github.BaseAddress = new Uri("https://api.github.com/");
        _github.Timeout = TimeSpan.FromMinutes(10);
        _github.DefaultRequestHeaders.UserAgent.ParseAdd(AppName.Value);
    }

    /// <summary>
    /// The newest release, if it is newer than <paramref name="installed"/>; none when there isn't one, or when GitHub
    /// can't be reached or answers something else (the next start asks again).
    /// </summary>
    public async Task<AppRelease?> NewerThanAsync(string installed, CancellationToken cancellationToken)
    {
        if (Parse(installed) is not { } current)
        {
            return null;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(CheckTimeout);
        LatestRelease? latest;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"repos/{Repository}/releases/latest");
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var response = await _github.SendAsync(request, timeout.Token);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            latest = await response.Content.ReadFromJsonAsync<LatestRelease>(timeout.Token);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
        {
            return null;
        }

        if (latest?.TagName is not ['v', .. var name] || Parse(name) is not { } version || version <= current)
        {
            return null;
        }

        // Checked once parsed, so a path's "../" can't lead out of this repository's downloads.
        var apk = latest.Assets?.FirstOrDefault(a => a?.Name == $"teddy-{name}.apk")?.Download;
        return Uri.TryCreate(apk, UriKind.Absolute, out var uri) && uri.AbsoluteUri.StartsWith(Downloads, StringComparison.Ordinal)
            ? new AppRelease(version, uri)
            : null;
    }

    /// <summary>Downloads the release's APK and hands it to <paramref name="installer"/>. A failure throws.</summary>
    public async Task InstallAsync(AppRelease release, IAppInstaller installer, CancellationToken cancellationToken)
    {
        using var response = await _github.GetAsync(release.Apk, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();
        await using var apk = await response.Content.ReadAsStreamAsync(cancellationToken);
        await installer.InstallAsync(apk, cancellationToken);
    }

    // X.Y.Z only, as the release workflow tags them.
    private static Version? Parse(string text) =>
        Version.TryParse(text, out var version) && version is { Build: >= 0, Revision: -1 } ? version : null;

    private sealed record LatestRelease(
        [property: JsonPropertyName("tag_name")] string? TagName,
        [property: JsonPropertyName("assets")] IReadOnlyList<Asset?>? Assets);

    private sealed record Asset(
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("browser_download_url")] string? Download);
}
