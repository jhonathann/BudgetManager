using System.Text.Json;

namespace BudgetManager.Ui.Capture;

/// <summary>
/// The notifications the phone recorded (D7, #111): every app that posted one is noted (its name only), and only the
/// apps the user switched on have theirs kept, as they came, for building the banks' parsers. All of it stays on the
/// phone (<see cref="ICaptureStore"/>) for <see cref="Kept"/>, then goes by itself; an app switched on stays listed.
/// </summary>
public sealed class CapturedNotifications(ICaptureStore store, TimeProvider time, int mostKept = CapturedNotifications.MostKept)
{
    /// <summary>How long a notification, or an app not switched on, is kept.</summary>
    public static readonly TimeSpan Kept = TimeSpan.FromDays(30);

    /// <summary>The most kept (by default), the oldest going first: a bank posting without end can't fill the phone.</summary>
    public const int MostKept = 5000;

    /// <summary>The longest text kept of a notification's title or body.</summary>
    public const int LongestText = 2000;

    /// <summary>Raised after a change (a notification, an app seen, a switch), on the thread that made it.</summary>
    public event Action? Changed;

    /// <summary>
    /// A notification the phone showed: its app is noted (once a day is enough), and the notification kept when that
    /// app is switched on.
    /// </summary>
    public async Task SeenAsync(string app, string label, DateTimeOffset postedAt, string? title, string? text)
    {
        var changed = false;
        await store.ChangeAsync(saved =>
        {
            var now = time.GetUtcNow();
            var state = Prune(Read(saved), now, out var pruned);
            var known = state.Apps.FirstOrDefault(a => a.Package == app);
            var apps = known is null
                ? [.. state.Apps, new CaptureApp(app, label, Recording: false, now)]
                : known.LastSeen.Date == now.Date && known.Label == label
                    ? state.Apps
                    : state.Apps.Select(a => a.Package == app ? a with { Label = label, LastSeen = now } : a).ToList();
            var notifications = state.Notifications;
            if ((known?.Recording ?? false))
            {
                var kept = new CapturedNotification(Guid.CreateVersion7(), app, postedAt, Short(title), Short(text));
                notifications = [.. notifications.Skip(Math.Max(0, notifications.Count + 1 - mostKept)), kept];
            }

            changed = pruned || !ReferenceEquals(apps, state.Apps) || !ReferenceEquals(notifications, state.Notifications);
            return changed ? Write(new CaptureState(apps, notifications)) : null;
        });
        if (changed)
        {
            Changed?.Invoke();
        }
    }

    /// <summary>Switches an app's recording on or off; off forgets what it kept.</summary>
    public async Task SetRecordingAsync(string app, bool recording)
    {
        await store.ChangeAsync(saved =>
        {
            var state = Read(saved);
            return Write(new CaptureState(
                [.. state.Apps.Select(a => a.Package == app ? a with { Recording = recording } : a)],
                recording ? state.Notifications : [.. state.Notifications.Where(n => n.App != app)]));
        });
        Changed?.Invoke();
    }

    /// <summary>The apps noted (switched-on ones first, then by name), with how many notifications each kept.</summary>
    public async Task<IReadOnlyList<CaptureAppSummary>> AppsAsync()
    {
        var state = Prune(Read(await store.ChangeAsync(_ => null)), time.GetUtcNow(), out _);
        return [.. state.Apps
            .OrderByDescending(a => a.Recording).ThenBy(a => a.Label, StringComparer.CurrentCultureIgnoreCase)
            .Select(a => new CaptureAppSummary(a.Package, a.Label, a.Recording, state.Notifications.Count(n => n.App == a.Package)))];
    }

    private static CaptureState Prune(CaptureState state, DateTimeOffset now, out bool pruned)
    {
        var since = now - Kept;
        var apps = state.Apps.Where(a => a.Recording || a.LastSeen >= since).ToList();
        var notifications = state.Notifications.Where(n => n.PostedAt >= since).ToList();
        pruned = apps.Count != state.Apps.Count || notifications.Count != state.Notifications.Count;
        return pruned ? new CaptureState(apps, notifications) : state;
    }

    private static string? Short(string? text) => text is { Length: > LongestText } ? text[..LongestText] : text;

    private static CaptureState Read(string? saved)
    {
        if (saved is null)
        {
            return new CaptureState([], []);
        }

        try
        {
            return JsonSerializer.Deserialize<CaptureState>(saved, Json) ?? new CaptureState([], []);
        }
        catch (JsonException)
        {
            return new CaptureState([], []); // unreadable (a broken write): it starts again
        }
    }

    private static string Write(CaptureState state) => JsonSerializer.Serialize(state, Json);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
}

/// <summary>An app that posted a notification, and whether its notifications are kept.</summary>
public sealed record CaptureApp(string Package, string Label, bool Recording, DateTimeOffset LastSeen);

/// <summary>A notification kept as it came (D7: only on the phone).</summary>
public sealed record CapturedNotification(Guid Id, string App, DateTimeOffset PostedAt, string? Title, string? Text);

/// <summary>An app as the screen shows it.</summary>
public sealed record CaptureAppSummary(string Package, string Label, bool Recording, int Kept);

internal sealed record CaptureState(IReadOnlyList<CaptureApp> Apps, IReadOnlyList<CapturedNotification> Notifications);
