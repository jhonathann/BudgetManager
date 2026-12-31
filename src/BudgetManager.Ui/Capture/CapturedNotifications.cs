using System.Text.Json;
using BudgetManager.Contracts;

namespace BudgetManager.Ui.Capture;

/// <summary>
/// The notifications the phone recorded (D7, #111): every app that posted one, or was showing one when the phone
/// connected Teddy (#151), is noted (its name only), and only the apps the user switched on have theirs kept, as they
/// came, for building the banks' parsers. All of it stays on the phone (<see cref="ICaptureStore"/>) for <see cref="KeptFor"/>, then goes by itself (whenever anything reads or
/// writes it); an app switched on stays listed. Nothing is recorded while no one is signed in on the device: being
/// signed out forgets it all (<see cref="ForgetAllAsync"/>), and signing in starts again (<see cref="ResumeAsync"/>).
/// A failure of the phone's storage is handled here, as the outbox does: a change says whether it was saved. A bank's
/// samples leave the phone masked, one app at a time (<see cref="SamplesAsync"/>), and a sign-out deletes them too.
/// </summary>
public sealed class CapturedNotifications(ICaptureStore store, TimeProvider time, ICaptureDevice device)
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

    private DateOnly? _agedSamplesSwept; // the day the exports that aged were last deleted

    /// <summary>Raised after a change (a notification, an app seen, a switch), on the thread that made it.</summary>
    public event Action? Changed;

    /// <summary>
    /// A notification the phone showed: unless it is ongoing (a call, a download) or a group's summary, its app is noted
    /// (once a day is enough), and the notification kept when that app is switched on and it isn't the one last kept
    /// again (Android reports a notification's updates too). Not kept when the phone's storage fails: the next one tries.
    /// The first one of a day also deletes the samples exported more than <see cref="KeptFor"/> ago (Teddy can run for
    /// weeks without starting again).
    /// </summary>
    public async Task SeenAsync(PostedNotification posted)
    {
        ArgumentNullException.ThrowIfNull(posted);
        await ForgetAgedSamplesAsync(daily: true);
        if (Counts(posted.Ongoing, posted.Summary) && await ChangeAsync(state => Seen(state, posted)) == true)
        {
            Changed?.Invoke();
        }
    }

    /// <summary>
    /// The notifications already showing when the phone connects Teddy (#151): only their apps are noted, as a new
    /// notification's would be, so the banks can be switched on without waiting for the next one. Nothing they say is
    /// given here nor kept, not even a switched-on app's. An app counts from when its notification was posted: one
    /// showing for more than <see cref="KeptFor"/> isn't noted, and it never makes an app seen later look older.
    /// </summary>
    public async Task ShowingAsync(IReadOnlyList<ShowingNotification> showing)
    {
        ArgumentNullException.ThrowIfNull(showing);
        if (await ChangeAsync(state => Showing(state, showing)) == true)
        {
            Changed?.Invoke();
        }
    }

    /// <summary>Switches an app's recording on or off; off forgets what it kept. False when it couldn't be saved.</summary>
    public async Task<bool> SetRecordingAsync(string app, bool recording)
    {
        var saved = await ChangeAsync(state => state with
        {
            Apps = [.. state.Apps.Select(a => a.Package == app ? a with { Recording = recording } : a)],
            Notifications = recording ? state.Notifications : [.. state.Notifications.Where(n => n.App != app)],
        });
        if (saved == true)
        {
            Changed?.Invoke();
        }

        return saved is not null;
    }

    /// <summary>
    /// No one is signed in on the device (signed out, revoked, or its token unreadable): everything goes (even what an
    /// older or newer app kept, and the samples it exported to Downloads), and nothing is recorded until
    /// <see cref="ResumeAsync"/>. Nothing written when there is nothing to forget. False when it couldn't be saved (tried
    /// again the next time).
    /// </summary>
    public async Task<bool> ForgetAllAsync()
    {
        var forgotten = await ForgetKeptAsync(); // first: nothing the exports do can keep what was captured
        return await device.ForgetSamplesAsync(olderThan: null) && forgotten;
    }

    private async Task<bool> ForgetKeptAsync()
    {
        try
        {
            var forgot = false;
            await store.ChangeAsync((saved, _) =>
            {
                forgot = Read(saved) is not { Paused: true, Apps.Count: 0, Notifications.Count: 0 };
                return forgot ? Write(Nothing) : null;
            });
            if (forgot)
            {
                Changed?.Invoke();
            }

            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }

    /// <summary>
    /// The device is signed in: recording goes on (apps noted again, switched off, after a sign-out), then the samples
    /// exported more than <see cref="KeptFor"/> ago go (after: a sign-out right behind it pauses what this resumed).
    /// </summary>
    public async Task<bool> ResumeAsync()
    {
        var resumed = await ChangeAsync(state => state.Paused ? state with { Paused = false } : state) is not null;
        await ForgetAgedSamplesAsync(daily: false);
        return resumed;
    }

    /// <summary>
    /// Saves one app's samples to the phone's Downloads (<see cref="SamplesAsync"/>, then the device): the samples (null
    /// when what is kept can't be read; none kept: a count of 0, nothing saved) and the file's name as saved (null when
    /// it couldn't be, or the device signed out meanwhile: then the file goes again, as on a sign-out).
    /// </summary>
    public async Task<(MaskedSamples? Samples, string? File)> ExportAsync(string app, string? name)
    {
        var samples = await SamplesAsync(app, name);
        if (samples is not { Count: > 0 })
        {
            return (samples, null);
        }

        var file = await device.SaveSamplesAsync(samples);
        if (await CurrentAsync() is not { Paused: false })
        {
            await device.ForgetSamplesAsync(olderThan: null); // signed out while it saved: nothing outlives it
            return (samples, null);
        }

        return (samples, file);
    }

    // The samples exported more than KeptFor ago go: at a sign-in, and once a day as notifications come (daily).
    private async Task ForgetAgedSamplesAsync(bool daily)
    {
        var today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
        if (daily && _agedSamplesSwept == today)
        {
            return;
        }

        _agedSamplesSwept = today;
        await device.ForgetSamplesAsync(olderThan: time.GetUtcNow() - KeptFor);
    }

    /// <summary>
    /// The apps noted, with how many notifications each kept: switched-on ones first, then by name. Empty while what is
    /// kept is from an app this one can't read (left alone), or can't be read at all. What has aged goes, if it can be
    /// written then; it shows as gone either way.
    /// </summary>
    public async Task<IReadOnlyList<CaptureAppSummary>> AppsAsync()
    {
        var state = await CurrentAsync();
        var counts = (state?.Notifications ?? []).GroupBy(n => n.App).ToDictionary(g => g.Key, g => g.Count());
        return [.. (state?.Apps ?? [])
            .OrderByDescending(a => a.Recording).ThenBy(a => a.Label, StringComparer.CurrentCultureIgnoreCase)
            .Select(a => new CaptureAppSummary(a.Package, a.Label, a.Recording, counts.GetValueOrDefault(a.Package)))];
    }

    /// <summary>
    /// One app's samples to export (#111 part 2, <see cref="CaptureSamples"/>): its notifications kept, masked, with the
    /// signed-in member's <paramref name="name"/> hidden, named for now in the phone's time; what has aged is left out.
    /// Null when what is kept can't be read (the phone's storage failed, or another version of Teddy kept it).
    /// </summary>
    public async Task<MaskedSamples?> SamplesAsync(string app, string? name)
    {
        if (await CurrentAsync() is not { } state)
        {
            return null;
        }

        var label = state.Apps.Where(a => a.Package == app).Select(a => a.Label).DefaultIfEmpty(app).First();
        return MaskedSamples.Of(label, app, state.Notifications.Where(n => n.App == app), name, time.GetLocalNow());
    }

    // What is kept now, what has aged gone (written if it can be, and gone either way); null when it can't be read.
    private async Task<Stored?> CurrentAsync()
    {
        Stored? state = null;
        await ChangeAsync(current => state = current);
        return state;
    }

    // One change: what has aged goes first (written even when the change itself is none). A text this app can't read is
    // never written over, unless it wasn't written for KeptFor: then all it held has aged too, and it goes (paused, as
    // nothing is known of who signed in). True when written, false when nothing was, null when the phone's storage failed.
    private async Task<bool?> ChangeAsync(Func<Stored, Stored> change)
    {
        var written = false;
        try
        {
            await store.ChangeAsync((saved, writtenAt) =>
            {
                var now = time.GetUtcNow();
                if (Read(saved) is not { } state)
                {
                    written = writtenAt < now - KeptFor;
                    return written ? Write(Nothing) : null;
                }

                var next = change(Prune(state, now));
                written = !ReferenceEquals(next, state);
                return written ? Write(next) : null;
            });
            return written;
        }
        catch (IOException)
        {
            return null;
        }
    }

    private Stored Seen(Stored state, PostedNotification posted)
    {
        if (state.Paused)
        {
            return state;
        }

        var now = time.GetUtcNow();
        var known = Known(state.Apps, posted.App);
        var apps = Noted(state.Apps, posted.App, posted.Label, now);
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

    private Stored Showing(Stored state, IReadOnlyList<ShowingNotification> showing)
    {
        if (state.Paused)
        {
            return state;
        }

        var now = time.GetUtcNow();
        var apps = state.Apps;
        foreach (var shown in showing.Where(s => Counts(s.Ongoing, s.Summary) && s.PostedAt >= now - KeptFor))
        {
            var at = shown.PostedAt > now ? now : shown.PostedAt; // never ahead of the phone's clock
            if (Known(apps, shown.App) is not { } known || known.LastSeen < at)
            {
                apps = Noted(apps, shown.App, shown.Label, at);
            }
        }

        return ReferenceEquals(apps, state.Apps) ? state : state with { Apps = apps };
    }

    // An ongoing notification (a call, a download) and a group's summary say nothing of their own.
    private static bool Counts(bool ongoing, bool summary) => !ongoing && !summary;

    private static CaptureApp? Known(IReadOnlyList<CaptureApp> apps, string app) => apps.FirstOrDefault(a => a.Package == app);

    // An app seen then: a new one switched off; one already noted that day under that name, as it is (the same list).
    private static IReadOnlyList<CaptureApp> Noted(IReadOnlyList<CaptureApp> apps, string app, string label, DateTimeOffset at) =>
        Known(apps, app) is not { } known ? [.. apps, new CaptureApp(app, label, Recording: false, at)]
        : known.LastSeen.Date == at.Date && known.Label == label ? apps
        : [.. apps.Select(a => a.Package == app ? a with { Label = label, LastSeen = at } : a)];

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

/// <summary>
/// A notification already showing when the phone connected Teddy (#151): whose it is and when it was posted, never what
/// it says.
/// </summary>
public sealed record ShowingNotification(string App, string Label, DateTimeOffset PostedAt, bool Ongoing = false, bool Summary = false);

/// <summary>
/// An app that posted a notification (or was showing one, #151), whether its notifications are kept, and when its latest
/// one came (for one already showing, when it was posted).
/// </summary>
public sealed record CaptureApp(string Package, string Label, bool Recording, DateTimeOffset LastSeen);

/// <summary>A notification kept as it came (D7: only on the phone), with Android's key for it.</summary>
public sealed record CapturedNotification(Guid Id, string App, string? Key, DateTimeOffset PostedAt, string? Title, string? Text);

/// <summary>An app as the screen shows it, with how many of its notifications are kept.</summary>
public sealed record CaptureAppSummary(string Package, string Label, bool Recording, int Kept);
