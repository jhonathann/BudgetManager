using BudgetManager.Ui.Capture;
using Microsoft.Extensions.Time.Testing;

namespace BudgetManager.Ui.Tests.Capture;

/// <summary>
/// What the phone keeps of its notifications (D7, #111): every app noted, only the switched-on ones' notifications kept,
/// for 30 days, and nothing while no one is signed in. Apps and messages are made up (D12).
/// </summary>
public class CapturedNotificationsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 27, 15, 0, 0, TimeSpan.Zero);
    private readonly FakeTimeProvider _clock = new(Now);
    private readonly MemoryCaptureStore _store;

    public CapturedNotificationsTests() => _store = new MemoryCaptureStore(_clock);

    private readonly FakeCaptureDevice _device = new();

    private CapturedNotifications Captured() => new(_store, _clock, _device);

    private static PostedNotification Posted(string app, string label = "Banco Ejemplo", string? title = null, string? text = null, string? key = null, DateTimeOffset? at = null) =>
        new(app, label, key, at ?? Now, title, text);

    // Signed in: what a device does before anything else is noted.
    private async Task<CapturedNotifications> SignedInAsync()
    {
        var captured = Captured();
        await captured.ResumeAsync();
        return captured;
    }

    private async Task<CapturedNotifications> RecordingAsync(string app = "com.example.bank")
    {
        var captured = await SignedInAsync();
        await captured.SeenAsync(Posted(app));
        await captured.SetRecordingAsync(app, recording: true);
        return captured;
    }

    [Fact]
    public async Task Before_anyone_signs_in_nothing_is_noted()
    {
        var captured = Captured();

        await captured.SeenAsync(Posted("com.example.bank"));

        Assert.Empty(await captured.AppsAsync());
        Assert.Null(_store.Text);
    }

    [Fact]
    public async Task An_app_that_posts_is_noted_switched_off_and_keeps_nothing()
    {
        var captured = await SignedInAsync();

        await captured.SeenAsync(Posted("com.example.bank", title: "Compra", text: "Compraste $ 9.999 en Tienda"));

        Assert.Equal([new CaptureAppSummary("com.example.bank", "Banco Ejemplo", Recording: false, Kept: 0)], await captured.AppsAsync());
        Assert.DoesNotContain("Compraste", _store.Text, StringComparison.Ordinal);
    }

    // ---- The ones already showing when the phone connects Teddy (#151)

    private static ShowingNotification Showing(string app, string label = "Banco Ejemplo", DateTimeOffset? at = null) => new(app, label, at ?? Now);

    [Fact]
    public async Task Apps_with_a_notification_already_showing_are_noted_switched_off_at_once()
    {
        var captured = await SignedInAsync();
        var changes = 0;
        captured.Changed += () => changes++;
        var writes = _store.Writes;

        await captured.ShowingAsync([Showing("com.example.bank"), Showing("com.example.chat", "Chat"), Showing("com.example.chat", "Chat")]);

        Assert.Equal(
            [new CaptureAppSummary("com.example.bank", "Banco Ejemplo", Recording: false, Kept: 0), new CaptureAppSummary("com.example.chat", "Chat", Recording: false, Kept: 0)],
            await captured.AppsAsync());
        Assert.Equal((writes + 1, 1), (_store.Writes, changes)); // together
    }

    [Fact]
    public async Task Ongoing_ones_and_group_summaries_already_showing_are_not_noted()
    {
        var captured = await SignedInAsync();

        await captured.ShowingAsync([Showing("com.example.music") with { Ongoing = true }, Showing("com.example.chat") with { Summary = true }]);

        Assert.Empty(await captured.AppsAsync());
    }

    [Fact]
    public async Task Signed_out_what_is_showing_is_not_noted()
    {
        var captured = await RecordingAsync();
        await captured.ForgetAllAsync();

        await captured.ShowingAsync([Showing("com.example.chat")]);

        Assert.Empty(await captured.AppsAsync());
    }

    [Fact]
    public async Task What_is_showing_from_a_switched_on_app_keeps_nothing_and_leaves_it_on()
    {
        var captured = await RecordingAsync();
        var writes = _store.Writes;

        await captured.ShowingAsync([Showing("com.example.bank")]);

        Assert.Equal(new CaptureAppSummary("com.example.bank", "Banco Ejemplo", Recording: true, Kept: 0), (await captured.AppsAsync()).Single());
        Assert.Equal(writes, _store.Writes);

        _clock.Advance(TimeSpan.FromDays(1));
        await captured.ShowingAsync([Showing("com.example.bank", at: Now.AddDays(1))]); // seen later: noted again

        Assert.Equal(new CaptureAppSummary("com.example.bank", "Banco Ejemplo", Recording: true, Kept: 0), (await captured.AppsAsync()).Single());
        Assert.Equal(writes + 1, _store.Writes);
    }

    [Fact]
    public async Task An_app_counts_from_when_what_it_is_showing_was_posted()
    {
        var captured = await SignedInAsync();

        await captured.ShowingAsync([
            Showing("com.example.old", "Vieja", Now - CapturedNotifications.KeptFor - TimeSpan.FromMinutes(1)),
            Showing("com.example.last", "Al límite", Now - CapturedNotifications.KeptFor),
            Showing("com.example.ahead", "Adelantada", Now.AddDays(5)),
            Showing("com.example.bank"),
        ]);

        Assert.Equal(["Adelantada", "Al límite", "Banco Ejemplo"], (await captured.AppsAsync()).Select(a => a.Label)); // the old one has aged
        _clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(["Adelantada", "Banco Ejemplo"], (await captured.AppsAsync()).Select(a => a.Label));
        _clock.Advance(CapturedNotifications.KeptFor);
        Assert.Empty(await captured.AppsAsync()); // none ahead of the phone's clock
    }

    [Fact]
    public async Task What_is_showing_moves_an_app_forward_but_never_back()
    {
        var captured = await SignedInAsync();
        await captured.ShowingAsync([Showing("com.example.bank", "Banco", Now.AddDays(-10)), Showing("com.example.chat", "Chat", Now.AddDays(-10))]);

        await captured.ShowingAsync([Showing("com.example.bank", "Banco nuevo", Now.AddDays(-2)), Showing("com.example.chat", "Chat viejo", Now.AddDays(-12))]);

        Assert.Equal(["Banco nuevo", "Chat"], (await captured.AppsAsync()).Select(a => a.Label));
        _clock.Advance(TimeSpan.FromDays(19));
        Assert.Equal(2, (await captured.AppsAsync()).Count); // the chat's would be gone, had it gone back to 12 days ago
        _clock.Advance(TimeSpan.FromDays(2));
        Assert.Equal(["Banco nuevo"], (await captured.AppsAsync()).Select(a => a.Label)); // 23 days after its latest
    }

    [Fact]
    public async Task With_nothing_showing_or_only_what_has_aged_nothing_is_written()
    {
        var captured = await SignedInAsync();
        var writes = _store.Writes;

        await captured.ShowingAsync([]);
        await captured.ShowingAsync([Showing("com.example.old", at: Now - CapturedNotifications.KeptFor - TimeSpan.FromMinutes(1))]);

        Assert.Equal(writes, _store.Writes);
        await Assert.ThrowsAsync<ArgumentNullException>(() => captured.ShowingAsync(null!));
    }

    [Fact]
    public async Task Switched_on_its_notifications_are_kept_as_they_came_and_off_forgets_them()
    {
        var captured = await RecordingAsync();

        await captured.SeenAsync(Posted("com.example.bank", title: "Compra", text: "Compraste $ 9.999 en Tienda"));
        await captured.SeenAsync(Posted("com.example.bank"));

        Assert.Equal(2, (await captured.AppsAsync()).Single().Kept);
        Assert.Contains("Compraste $ 9.999 en Tienda", _store.Text, StringComparison.Ordinal);

        await captured.SetRecordingAsync("com.example.bank", recording: false);

        Assert.Equal(new CaptureAppSummary("com.example.bank", "Banco Ejemplo", false, 0), (await captured.AppsAsync()).Single());
        Assert.DoesNotContain("Compraste", _store.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Ongoing_notifications_and_group_summaries_are_not_noted()
    {
        var captured = await SignedInAsync();

        await captured.SeenAsync(Posted("com.example.music") with { Ongoing = true });
        await captured.SeenAsync(Posted("com.example.chat") with { Summary = true });

        Assert.Empty(await captured.AppsAsync());
    }

    [Fact]
    public async Task The_same_notification_reported_again_as_it_was_is_kept_once()
    {
        var captured = await RecordingAsync();

        await captured.SeenAsync(Posted("com.example.bank", text: "Compraste $ 9.999", key: "k1"));
        await captured.SeenAsync(Posted("com.example.bank", text: "Compraste $ 9.999", key: "k1")); // an update, unchanged
        await captured.SeenAsync(Posted("com.example.bank", text: "Compraste $ 9.999 en Tienda", key: "k1")); // updated: kept
        await captured.SeenAsync(Posted("com.example.bank", text: "Compraste $ 9.999", key: "k2")); // another notification
        await captured.SeenAsync(Posted("com.example.bank", text: "Sin clave"));
        await captured.SeenAsync(Posted("com.example.bank", text: "Sin clave")); // no key to tell them apart: both kept

        Assert.Equal(5, (await captured.AppsAsync()).Single().Kept);
    }

    [Fact]
    public async Task Switched_on_apps_come_first_then_by_name()
    {
        var captured = await SignedInAsync();
        foreach (var (app, label) in new[] { ("b", "zeta"), ("a", "Alfa"), ("c", "Mensajes") })
        {
            await captured.SeenAsync(Posted(app, label));
        }

        await captured.SetRecordingAsync("b", recording: true);

        Assert.Equal(["zeta", "Alfa", "Mensajes"], (await captured.AppsAsync()).Select(a => a.Label));
    }

    [Fact]
    public async Task After_30_days_notifications_go_from_the_phone_on_being_read_and_so_do_apps_not_switched_on()
    {
        var captured = await RecordingAsync();
        await captured.SeenAsync(Posted("com.example.chat", "Chat"));
        await captured.SeenAsync(Posted("com.example.bank", title: "Compra", text: "Vieja"));

        _clock.Advance(CapturedNotifications.KeptFor + TimeSpan.FromMinutes(1));
        var apps = await captured.AppsAsync(); // no new notification: reading is enough

        Assert.Equal([new CaptureAppSummary("com.example.bank", "Banco Ejemplo", true, 0)], apps);
        Assert.DoesNotContain("Vieja", _store.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("com.example.chat", _store.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task After_30_days_a_switch_doesnt_write_back_what_aged()
    {
        var captured = await RecordingAsync();
        await captured.SeenAsync(Posted("com.example.bank", text: "Vieja"));
        _clock.Advance(CapturedNotifications.KeptFor + TimeSpan.FromMinutes(1));

        await captured.SetRecordingAsync("com.example.bank", recording: true);

        Assert.DoesNotContain("Vieja", _store.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task At_most_5000_are_kept_the_oldest_going_first()
    {
        var full = string.Join(",", Enumerable.Range(0, 5000).Select(i =>
            $$"""{"id":"{{Guid.CreateVersion7()}}","app":"com.example.bank","key":null,"postedAt":"{{Now:O}}","title":null,"text":"n{{i}}"}"""));
        _store.Text = $$"""{"version":1,"paused":false,"apps":[{"package":"com.example.bank","label":"Banco Ejemplo","recording":true,"lastSeen":"{{Now:O}}"}],"notifications":[{{full}}]}""";
        var captured = Captured();

        await captured.SeenAsync(Posted("com.example.bank", text: "nueva"));

        Assert.Equal(5000, (await captured.AppsAsync()).Single().Kept);
        Assert.DoesNotContain("\"n0\"", _store.Text, StringComparison.Ordinal);
        Assert.Contains("\"nueva\"", _store.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_long_title_or_text_is_cut()
    {
        var captured = await RecordingAsync();
        var longText = new string('x', CapturedNotifications.LongestText + 10);

        await captured.SeenAsync(Posted("com.example.bank", title: longText, text: longText));

        Assert.DoesNotContain(new string('x', CapturedNotifications.LongestText + 1), _store.Text, StringComparison.Ordinal);
        Assert.Contains(new string('x', CapturedNotifications.LongestText), _store.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_app_seen_again_the_same_day_under_the_same_name_writes_nothing()
    {
        var captured = await SignedInAsync();
        var changes = 0;
        captured.Changed += () => changes++;
        await captured.SeenAsync(Posted("com.example.chat", "Chat"));
        var writes = _store.Writes;

        await captured.SeenAsync(Posted("com.example.chat", "Chat"));

        Assert.Equal((writes, 1), (_store.Writes, changes));
    }

    [Fact]
    public async Task An_app_seen_on_another_day_or_under_a_new_name_is_noted_again()
    {
        var captured = await SignedInAsync();
        await captured.SeenAsync(Posted("com.example.chat", "Chat"));
        await captured.SeenAsync(Posted("com.example.bank"));
        var writes = _store.Writes;

        await captured.SeenAsync(Posted("com.example.chat", "Chat nuevo"));
        _clock.Advance(TimeSpan.FromDays(1));
        await captured.SeenAsync(Posted("com.example.chat", "Chat nuevo"));

        Assert.Equal(["Banco Ejemplo", "Chat nuevo"], (await captured.AppsAsync()).Select(a => a.Label)); // the other app as it was
        Assert.Equal(writes + 2, _store.Writes);
    }

    [Fact]
    public async Task Signing_out_forgets_everything_and_nothing_is_noted_until_signing_in_again()
    {
        var captured = await RecordingAsync();
        await captured.SeenAsync(Posted("com.example.bank", text: "Compraste $ 9.999"));
        var changes = 0;
        captured.Changed += () => changes++;

        await captured.ForgetAllAsync();
        await captured.SeenAsync(Posted("com.example.bank", text: "Otra"));

        Assert.Equal(1, changes);
        Assert.Empty(await captured.AppsAsync());
        Assert.DoesNotContain("Compraste", _store.Text, StringComparison.Ordinal);

        Assert.True(await captured.ResumeAsync());
        await captured.SeenAsync(Posted("com.example.bank"));

        Assert.Equal([new CaptureAppSummary("com.example.bank", "Banco Ejemplo", false, 0)], await captured.AppsAsync()); // switched off again
    }

    [Fact]
    public async Task Signing_in_again_when_already_recording_writes_nothing()
    {
        var captured = await SignedInAsync();
        var writes = _store.Writes;

        await captured.ResumeAsync();

        Assert.Equal(writes, _store.Writes);
    }

    [Fact]
    public async Task It_is_kept_in_its_own_format_which_a_later_app_still_reads()
    {
        // Version 1, as a phone may hold it: a later app reads it (D7, #111).
        _store.Text = $$"""{"version":1,"paused":false,"apps":[{"package":"com.example.bank","label":"Banco Ejemplo","recording":true,"lastSeen":"{{Now:O}}"}],"notifications":[{"id":"{{Guid.CreateVersion7()}}","app":"com.example.bank","key":"k1","postedAt":"{{Now:O}}","title":"Compra","text":"Compraste $ 9.999"}]}""";

        Assert.Equal([new CaptureAppSummary("com.example.bank", "Banco Ejemplo", true, 1)], await Captured().AppsAsync());
    }

    [Fact]
    public async Task It_writes_its_version()
    {
        var captured = await SignedInAsync();

        await captured.SeenAsync(Posted("com.example.bank"));

        Assert.StartsWith("""{"version":1,"paused":false,"apps":[{"package":"com.example.bank","label":"Banco Ejemplo","recording":false,""", _store.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("""{"version":2,"paused":false,"apps":[],"notifications":[]}""")]
    [InlineData("""{"version":1,"paused":false,"apps":null,"notifications":[]}""")]
    [InlineData("""{"version":1,"paused":false,"apps":[],"notifications":null}""")]
    [InlineData("null")]
    public async Task What_it_cant_read_shows_as_nothing_and_is_never_written_over(string kept)
    {
        _store.Text = kept;
        var captured = Captured();

        await captured.ResumeAsync();
        await captured.SeenAsync(Posted("com.example.bank"));
        await captured.SetRecordingAsync("com.example.bank", recording: true);

        Assert.Empty(await captured.AppsAsync());
        Assert.Equal(kept, _store.Text);
    }

    [Fact]
    public async Task Signing_out_clears_even_what_it_cant_read()
    {
        _store.Text = """{"version":2}""";

        await Captured().ForgetAllAsync();

        Assert.StartsWith("""{"version":1,"paused":true,"apps":[],"notifications":[]""", _store.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_switch_says_it_changed()
    {
        var captured = await SignedInAsync();
        var changes = 0;
        captured.Changed += () => changes++;

        await captured.SetRecordingAsync("com.example.bank", recording: true);

        Assert.Equal(1, changes);
    }

    [Fact]
    public async Task A_notification_with_nothing_given_is_refused()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() => Captured().SeenAsync(null!));
    }

    [Fact]
    public async Task What_it_cant_read_goes_once_it_wasnt_written_for_30_days()
    {
        _store.Text = """{"version":2,"paused":false}""";
        _store.WrittenAt = Now - CapturedNotifications.KeptFor - TimeSpan.FromMinutes(1); // all it held has aged too

        Assert.Empty(await Captured().AppsAsync());

        Assert.StartsWith("""{"version":1,"paused":true,""", _store.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task What_it_cant_read_written_within_30_days_stays()
    {
        _store.Text = """{"version":2,"paused":false}""";
        _store.WrittenAt = Now - CapturedNotifications.KeptFor + TimeSpan.FromMinutes(1);

        await Captured().AppsAsync();

        Assert.Equal("""{"version":2,"paused":false}""", _store.Text);
    }

    [Fact]
    public async Task Forgetting_when_there_is_nothing_to_forget_writes_nothing()
    {
        var captured = Captured();
        await captured.ForgetAllAsync(); // a first sign-out start: written once
        var writes = _store.Writes;

        Assert.True(await captured.ForgetAllAsync()); // every signed-out start
        Assert.Equal(writes, _store.Writes);
    }

    [Fact]
    public async Task When_the_phone_s_storage_fails_changes_say_they_werent_saved_and_nothing_throws()
    {
        var captured = await RecordingAsync();
        _store.WriteFails = true;

        await captured.SeenAsync(Posted("com.example.bank", text: "Compraste $ 9.999")); // left out, no exception
        Assert.False(await captured.SetRecordingAsync("com.example.bank", recording: false));
        Assert.False(await captured.ForgetAllAsync());
        _store.ReadFails = true;
        Assert.False(await captured.ResumeAsync());
        Assert.Empty(await captured.AppsAsync()); // not even read: nothing to show
    }

    [Fact]
    public async Task What_aged_shows_as_gone_even_when_the_phone_cant_write_then()
    {
        var captured = await RecordingAsync();
        await captured.SeenAsync(Posted("com.example.chat", "Chat"));
        _clock.Advance(CapturedNotifications.KeptFor + TimeSpan.FromMinutes(1));
        _store.WriteFails = true; // the phone is full

        var apps = await captured.AppsAsync();

        Assert.Equal(["Banco Ejemplo"], apps.Select(a => a.Label)); // the chat, aged, shown gone; written by the next change
        Assert.Contains("com.example.chat", _store.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_apps_samples_are_its_notifications_kept_masked_and_named_for_the_phones_time()
    {
        _clock.SetLocalTimeZone(TimeZoneInfo.FindSystemTimeZoneById("America/Bogota"));
        var captured = await RecordingAsync();
        await captured.SeenAsync(Posted("com.example.bank", text: "Ana pagó $5.000"));
        await captured.SeenAsync(Posted("com.example.other", "Otro Banco"));
        await captured.SetRecordingAsync("com.example.other", recording: true);
        await captured.SeenAsync(Posted("com.example.other", "Otro Banco", text: "not this app's"));

        var samples = await captured.SamplesAsync("com.example.bank", "Ana");

        Assert.Equal((1, "teddy-muestras-com.example.bank-20261227-100000.jsonl"), (samples!.Count, samples.FileName)); // 15:00 UTC is 10:00 in Bogotá
        Assert.Contains("\"app\":\"Banco Ejemplo\",\"package\":\"com.example.bank\"", samples.Content, StringComparison.Ordinal);
        Assert.Contains(CaptureSamples.Name, samples.Content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_anything_kept_there_are_no_samples_and_unreadable_ones_are_none_to_read()
    {
        Assert.Equal(0, (await (await RecordingAsync()).SamplesAsync("com.example.bank", null))!.Count);
        _store.Text = "{}"; // a format this app can't read
        Assert.Null(await Captured().SamplesAsync("com.example.bank", null));
    }

    [Fact]
    public async Task Forgetting_everything_deletes_the_samples_exported_too_and_says_when_they_couldnt_be()
    {
        var captured = await RecordingAsync();
        await captured.SeenAsync(Posted("com.example.bank", text: "kept"));

        Assert.True(await captured.ForgetAllAsync());
        Assert.Null(_device.Forgot[^1]); // all of them (signing in asked for the aged ones first)

        await captured.ResumeAsync();
        await captured.SeenAsync(Posted("com.example.bank"));
        _device.ForgetFails = true;
        Assert.False(await captured.ForgetAllAsync()); // the sign-out says so
        Assert.Empty(await Captured().AppsAsync()); // what was captured went all the same
    }

    [Fact]
    public async Task Signing_in_deletes_the_samples_exported_more_than_30_days_ago()
    {
        await Captured().ResumeAsync();

        Assert.Equal([Now - CapturedNotifications.KeptFor], _device.Forgot);
    }

    [Fact]
    public async Task A_sign_out_right_behind_a_sign_in_keeps_recording_paused()
    {
        var captured = Captured();
        _device.ForgetHold = new TaskCompletionSource();
        var resuming = captured.ResumeAsync(); // held deleting the aged exports, after it resumed

        var forgetting = captured.ForgetAllAsync();
        _device.ForgetHold.SetResult();
        await Task.WhenAll(resuming, forgetting);
        await captured.SeenAsync(Posted("com.example.bank"));

        Assert.Empty(await captured.AppsAsync()); // signed out: nothing noted
    }

    [Fact]
    public async Task An_export_finished_after_a_sign_out_is_deleted_again()
    {
        var captured = await RecordingAsync();
        await captured.SeenAsync(Posted("com.example.bank", text: "kept"));
        _device.Hold = new TaskCompletionSource();
        var exporting = captured.ExportAsync("com.example.bank", null);

        await captured.ForgetAllAsync(); // while it saves
        _device.Hold.SetResult();
        var (samples, file) = await exporting;

        Assert.Equal((1, (string?)null), (samples!.Count, file));
        Assert.Equal([null, null], _device.Forgot.TakeLast(2)); // the sign-out's, then again once saved
    }

    [Fact]
    public async Task An_export_saves_one_apps_samples_and_says_its_name()
    {
        var captured = await RecordingAsync();
        await captured.SeenAsync(Posted("com.example.bank", text: "kept"));

        var (samples, file) = await captured.ExportAsync("com.example.bank", null);

        Assert.Equal(samples!.FileName.Replace(".jsonl", " (1).jsonl", StringComparison.Ordinal), file); // as the phone named it
        Assert.Equal((0, (string?)null), ((await captured.ExportAsync("com.example.other", null)).Samples!.Count, (await captured.ExportAsync("com.example.other", null)).File)); // none kept: nothing saved
        Assert.Single(_device.Saved);
    }

    [Fact]
    public async Task The_aged_exports_go_once_a_day_as_notifications_come()
    {
        var captured = Captured();

        await captured.SeenAsync(Posted("com.example.bank"));
        await captured.SeenAsync(Posted("com.example.bank"));
        _clock.Advance(TimeSpan.FromDays(1));
        await captured.SeenAsync(Posted("com.example.bank"));

        Assert.Equal([Now - CapturedNotifications.KeptFor, Now.AddDays(1) - CapturedNotifications.KeptFor], _device.Forgot);
    }
}
