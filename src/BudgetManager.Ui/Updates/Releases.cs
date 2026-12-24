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

    /// <summary>The most an APK of the app may be (it is tens of MB): more is refused, not written to the phone.</summary>
    public const long MaxApk = 200L * 1024 * 1024;

    private readonly HttpClient _github;
    private readonly TimeSpan _checkTimeout;
    private readonly TimeSpan _stallTimeout;
    private readonly long _maxApk;

    /// <summary>
    /// GitHub, through the platform's HTTP handler, or <paramref name="handler"/> (a test's, which may shorten the
    /// limits): the check gives up after 15 seconds, and a download that gets nothing for 30 seconds, or grows past
    /// <see cref="MaxApk"/>, fails.
    /// </summary>
    public Releases(HttpMessageHandler? handler = null, TimeSpan? checkTimeout = null, TimeSpan? stallTimeout = null, long maxApk = MaxApk)
    {
        // GitHub's API asks for a User-Agent: the app's name, nothing about the device. HttpClient's own timeout covers
        // a download only until its headers arrive; the stall timeout covers the rest, however long it takes.
        _github = handler is null ? new HttpClient() : new HttpClient(handler);
        _github.BaseAddress = new Uri("https://api.github.com/");
        _github.Timeout = TimeSpan.FromSeconds(30);
        _github.DefaultRequestHeaders.UserAgent.ParseAdd(AppName.Value);
        _checkTimeout = checkTimeout ?? TimeSpan.FromSeconds(15);
        _stallTimeout = stallTimeout ?? TimeSpan.FromSeconds(30);
        _maxApk = maxApk;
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
        timeout.CancelAfter(_checkTimeout);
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

    /// <summary>
    /// Downloads the release's APK into <paramref name="installer"/>'s file, then has it installed. A failure throws:
    /// <see cref="HttpRequestException"/> or a timeout's <see cref="TaskCanceledException"/> for GitHub, an
    /// <see cref="IOException"/> for a download that stalls, is too big or can't be written.
    /// </summary>
    public async Task InstallAsync(AppRelease release, IAppInstaller installer, CancellationToken cancellationToken)
    {
        using var response = await _github.GetAsync(release.Apk, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > _maxApk)
        {
            throw new IOException("The download is bigger than the app's APK can be.");
        }

        await using (var network = await response.Content.ReadAsStreamAsync(cancellationToken))
        await using (var file = installer.CreateDownload())
        {
            await CopyAsync(network, file, cancellationToken);
        }

        await installer.InstallAsync(cancellationToken);
    }

    // As Stream.CopyToAsync, but each read waits at most the stall timeout, and the whole is at most the cap.
    private async Task CopyAsync(Stream network, Stream file, CancellationToken cancellationToken)
    {
        var buffer = new byte[81920];
        long total = 0;
        while (true)
        {
            int read;
            using (var stall = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                stall.CancelAfter(_stallTimeout);
                try
                {
                    read = await network.ReadAsync(buffer, stall.Token);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    throw new IOException("The download stalled.");
                }
            }

            if (read == 0)
            {
                return;
            }

            total += read;
            if (total > _maxApk)
            {
                throw new IOException("The download is bigger than the app's APK can be.");
            }

            await file.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
        }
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
