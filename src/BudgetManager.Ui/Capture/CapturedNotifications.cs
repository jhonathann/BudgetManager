using System.Text.Json;
using BudgetManager.Contracts;

namespace BudgetManager.Ui.Capture;

/// <summary>
/// The notifications the phone recorded (D7, #111): every app that posted one is noted (its name only), and only the
/// apps the user switched on have theirs kept, as they came, for building the banks' parsers. All of it stays on the
/// phone (<see cref="ICaptureStore"/>) for <see cref="KeptFor"/>, then goes by itself (whenever anything reads or
/// writes it); an app switched on stays listed. Nothing is recorded while no one is signed in on the device: signing
/// out forgets it all (<see cref="ForgetAllAsync"/>), and signing in starts again (<see cref="ResumeAsync"/>).
/// </summary>
public sealed class CapturedNotifications(ICaptureStore store, TimeProvider time)
{
    /// <summary>How long a notification, or an app not switched on, is kept after its last notification.</summary>
    public static readonly TimeSpan KeptFor = TimeSpan.FromDays(30);

    /// <summary>The longest text kept of a notification's title or body.</summary>
    public const int LongestText = 2000;

    /// <summary>The version of how it is kept; a later app reads this one, and leaves alone one it can't read.</summary>
    public const int Version = 1;

    // The most kept, the oldest going first: a bank posting without end can't fill the phone.
    private const int MostKept = 5000;

    private static readonly Stored Nothing = new(Version, Paused: true, [], []);

    /// <summary>Raised after a change (a notification, an app seen, a switch), on the thread that made it.</summary>
    public event Action? Changed;

    /// <summary>
    /// A notification the phone showed: unless it is ongoing (a call, a download) or a group's summary, its app is noted
    /// (once a day is enough), and the notification kept when that app is switched on and it isn't the one last kept
    /// again (Android reports a notification's updates too).
    /// </summary>
    public async Task SeenAsync(PostedNotification posted)
    {
        ArgumentNullException.ThrowIfNull(posted);
        if (posted.Ongoing || posted.Summary)
        {
            return;
        }

        if (await ChangeAsync(state => Seen(state, posted)))
        {
            Changed?.Invoke();
        }
    }

    /// <summary>Switches an app's recording on or off; off forgets what it kept.</summary>
    public async Task SetRecordingAsync(string app, bool recording)
    {
        if (await ChangeAsync(state => state with
        {
            Apps = [.. state.Apps.Select(a => a.Package == app ? a with { Recording = recording } : a)],
            Notifications = recording ? state.Notifications : [.. state.Notifications.Where(n => n.App != app)],
        }))
        {
            Changed?.Invoke();
        }
    }

    /// <summary>
    /// The device was signed out or revoked: everything goes (even what an older or newer app kept), and nothing is
    /// recorded until <see cref="ResumeAsync"/>.
    /// </summary>
    public async Task ForgetAllAsync()
    {
        await store.ChangeAsync(_ => Write(Nothing));
        Changed?.Invoke();
    }

    /// <summary>The device is signed in: recording goes on (apps noted again, switched off, after a sign-out).</summary>
    public Task ResumeAsync() => ChangeAsync(state => state.Paused ? state with { Paused = false } : state);

    /// <summary>
    /// The apps noted, with how many notifications each kept: switched-on ones first, then by name. Empty while what is
    /// kept is from an app this one can't read (left alone).
    /// </summary>
    public async Task<IReadOnlyList<CaptureAppSummary>> AppsAsync()
    {
        Stored? state = null;
        await ChangeAsync(current =>
        {
            state = current;
            return current;
        });
        var counts = (state?.Notifications ?? []).GroupBy(n => n.App).ToDictionary(g => g.Key, g => g.Count());
        return [.. (state?.Apps ?? [])
            .OrderByDescending(a => a.Recording).ThenBy(a => a.Label, StringComparer.CurrentCultureIgnoreCase)
            .Select(a => new CaptureAppSummary(a.Package, a.Label, a.Recording, counts.GetValueOrDefault(a.Package)))];
    }

    // One change: what has aged goes first (written even when the change itself is none), and a text this app can't read
    // is never written over. True when something was written.
    private async Task<bool> ChangeAsync(Func<Stored, Stored> change)
    {
        var written = false;
        await store.ChangeAsync(saved =>
        {
            if (Read(saved) is not { } state)
            {
                return null;
            }

            var aged = Prune(state, time.GetUtcNow());
            var next = change(aged);
            written = !ReferenceEquals(next, state);
            return written ? Write(next) : null;
        });
        return written;
    }

    private Stored Seen(Stored state, PostedNotification posted)
    {
        if (state.Paused)
        {
            return state;
        }

        var now = time.GetUtcNow();
        var known = state.Apps.FirstOrDefault(a => a.Package == posted.App);
        var apps = known is null
            ? [.. state.Apps, new CaptureApp(posted.App, posted.Label, Recording: false, now)]
            : known.LastSeen.Date == now.Date && known.Label == posted.Label
                ? state.Apps
                : state.Apps.Select(a => a.Package == posted.App ? a with { Label = posted.Label, LastSeen = now } : a).ToList();
        var notifications = state.Notifications;
        var (title, text) = (Short(posted.Title), Short(posted.Text));
        if (known?.Recording == true && !Repeats(notifications, posted.Key, title, text))
        {
            var kept = new CapturedNotification(Guid.CreateVersion7(), posted.App, posted.Key, posted.PostedAt, title, text);
            notifications = [.. notifications.Skip(Math.Max(0, notifications.Count + 1 - MostKept)), kept];
        }

        return ReferenceEquals(apps, state.Apps) && ReferenceEquals(notifications, state.Notifications)
            ? state
            : state with { Apps = apps, Notifications = notifications };
    }

    // The same notification reported again, as it was: the last one kept under its key says the same.
    private static bool Repeats(IReadOnlyList<CapturedNotification> kept, string? key, string? title, string? text) =>
        key is not null && kept.LastOrDefault(n => n.Key == key) is { } last && last.Title == title && last.Text == text;

    private static Stored Prune(Stored state, DateTimeOffset now)
    {
        var since = now - KeptFor;
        var apps = state.Apps.Where(a => a.Recording || a.LastSeen >= since).ToList();
        var notifications = state.Notifications.Where(n => n.PostedAt >= since).ToList();
        return apps.Count == state.Apps.Count && notifications.Count == state.Notifications.Count
            ? state
            : state with { Apps = apps, Notifications = notifications };
    }

    private static string? Short(string? text) => text is { Length: > LongestText } ? text[..LongestText] : text;

    // What is kept, if this app can read it: nothing written yet reads as nothing kept, paused until a sign-in.
    private static Stored? Read(string? saved)
    {
        if (saved is null)
        {
            return Nothing;
        }

        try
        {
            return JsonSerializer.Deserialize<Stored>(saved, ContractJson.Options) is { Version: Version, Apps: not null, Notifications: not null } state
                ? state
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string Write(Stored state) => JsonSerializer.Serialize(state, ContractJson.Options);

    // How it is kept (Version): a later app reads it, or leaves it alone.
    private sealed record Stored(int Version, bool Paused, IReadOnlyList<CaptureApp> Apps, IReadOnlyList<CapturedNotification> Notifications);
}

/// <summary>A notification as the phone reported it (the Android app's listener builds it).</summary>
public sealed record PostedNotification(
    string App, string Label, string? Key, DateTimeOffset PostedAt, string? Title, string? Text, bool Ongoing = false, bool Summary = false);

/// <summary>An app that posted a notification, and whether its notifications are kept.</summary>
public sealed record CaptureApp(string Package, string Label, bool Recording, DateTimeOffset LastSeen);

/// <summary>A notification kept as it came (D7: only on the phone), with Android's key for it.</summary>
public sealed record CapturedNotification(Guid Id, string App, string? Key, DateTimeOffset PostedAt, string? Title, string? Text);

/// <summary>An app as the screen shows it, with how many of its notifications are kept.</summary>
public sealed record CaptureAppSummary(string Package, string Label, bool Recording, int Kept);
