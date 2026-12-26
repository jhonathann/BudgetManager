using BudgetManager.Ui.Capture;
using Microsoft.Extensions.Time.Testing;

namespace BudgetManager.Ui.Tests.Capture;

/// <summary>
/// What the phone keeps of its notifications (D7, #111): every app noted, only the switched-on ones' notifications kept,
/// for 30 days. Apps and messages are made up (D12).
/// </summary>
public class CapturedNotificationsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 27, 15, 0, 0, TimeSpan.Zero);
    private readonly FakeTimeProvider _clock = new(Now);
    private readonly MemoryCaptureStore _store = new();

    private CapturedNotifications Captured(int mostKept = CapturedNotifications.MostKept) => new(_store, _clock, mostKept);

    [Fact]
    public async Task An_app_that_posts_is_noted_switched_off_and_keeps_nothing()
    {
        var captured = Captured();

        await captured.SeenAsync("com.example.bank", "Banco Ejemplo", Now, "Compra", "Compraste $ 9.999 en Tienda");

        Assert.Equal([new CaptureAppSummary("com.example.bank", "Banco Ejemplo", Recording: false, Kept: 0)], await captured.AppsAsync());
        Assert.DoesNotContain("Compraste", _store.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Switched_on_its_notifications_are_kept_as_they_came_and_off_forgets_them()
    {
        var captured = Captured();
        await captured.SeenAsync("com.example.bank", "Banco Ejemplo", Now, null, null);
        await captured.SetRecordingAsync("com.example.bank", recording: true);

        await captured.SeenAsync("com.example.bank", "Banco Ejemplo", Now, "Compra", "Compraste $ 9.999 en Tienda");
        await captured.SeenAsync("com.example.bank", "Banco Ejemplo", Now, null, null);

        Assert.Equal(2, (await captured.AppsAsync()).Single().Kept);
        Assert.Contains("Compraste $ 9.999 en Tienda", _store.Text, StringComparison.Ordinal);

        await captured.SetRecordingAsync("com.example.bank", recording: false);

        Assert.Equal(new CaptureAppSummary("com.example.bank", "Banco Ejemplo", false, 0), (await captured.AppsAsync()).Single());
        Assert.DoesNotContain("Compraste", _store.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Switched_on_apps_come_first_then_by_name()
    {
        var captured = Captured();
        foreach (var (app, label) in new[] { ("b", "zeta"), ("a", "Alfa"), ("c", "Mensajes") })
        {
            await captured.SeenAsync(app, label, Now, null, null);
        }

        await captured.SetRecordingAsync("b", recording: true);

        Assert.Equal(["zeta", "Alfa", "Mensajes"], (await captured.AppsAsync()).Select(a => a.Label));
    }

    [Fact]
    public async Task After_30_days_notifications_go_and_so_do_apps_not_switched_on_but_a_switched_on_app_stays()
    {
        var captured = Captured();
        await captured.SeenAsync("com.example.bank", "Banco Ejemplo", Now, null, null);
        await captured.SeenAsync("com.example.chat", "Chat", Now, null, null);
        await captured.SetRecordingAsync("com.example.bank", recording: true);
        await captured.SeenAsync("com.example.bank", "Banco Ejemplo", Now, "Compra", "Vieja");

        _clock.Advance(CapturedNotifications.Kept + TimeSpan.FromMinutes(1));

        Assert.Equal([new CaptureAppSummary("com.example.bank", "Banco Ejemplo", true, 0)], await captured.AppsAsync());
        await captured.SeenAsync("com.example.other", "Otra", _clock.GetUtcNow(), null, null); // a write: what aged goes for good
        Assert.DoesNotContain("Vieja", _store.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("com.example.chat", _store.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task At_most_so_many_are_kept_the_oldest_going_first()
    {
        var captured = Captured(mostKept: 2);
        await captured.SeenAsync("com.example.bank", "Banco Ejemplo", Now, null, null);
        await captured.SetRecordingAsync("com.example.bank", recording: true);

        foreach (var text in new[] { "uno", "dos", "tres" })
        {
            await captured.SeenAsync("com.example.bank", "Banco Ejemplo", Now, null, text);
        }

        Assert.Equal(2, (await captured.AppsAsync()).Single().Kept);
        Assert.DoesNotContain("\"uno\"", _store.Text, StringComparison.Ordinal);
        Assert.Contains("\"tres\"", _store.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_long_title_or_text_is_cut()
    {
        var captured = Captured();
        await captured.SeenAsync("com.example.bank", "Banco Ejemplo", Now, null, null);
        await captured.SetRecordingAsync("com.example.bank", recording: true);
        var longText = new string('x', CapturedNotifications.LongestText + 10);

        await captured.SeenAsync("com.example.bank", "Banco Ejemplo", Now, longText, longText);

        Assert.DoesNotContain(new string('x', CapturedNotifications.LongestText + 1), _store.Text, StringComparison.Ordinal);
        Assert.Contains(new string('x', CapturedNotifications.LongestText), _store.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_app_seen_again_the_same_day_under_the_same_name_writes_nothing()
    {
        var captured = Captured();
        var changes = 0;
        captured.Changed += () => changes++;
        await captured.SeenAsync("com.example.chat", "Chat", Now, null, null);
        var writes = _store.Writes;

        await captured.SeenAsync("com.example.chat", "Chat", Now, null, null);

        Assert.Equal((writes, 1), (_store.Writes, changes));
    }

    [Fact]
    public async Task An_app_seen_on_another_day_or_under_a_new_name_is_noted_again()
    {
        var captured = Captured();
        await captured.SeenAsync("com.example.chat", "Chat", Now, null, null);
        await captured.SeenAsync("com.example.bank", "Banco Ejemplo", Now, null, null);

        await captured.SeenAsync("com.example.chat", "Chat nuevo", Now, null, null);
        _clock.Advance(TimeSpan.FromDays(1));
        await captured.SeenAsync("com.example.chat", "Chat nuevo", _clock.GetUtcNow(), null, null);

        Assert.Equal(["Banco Ejemplo", "Chat nuevo"], (await captured.AppsAsync()).Select(a => a.Label)); // the other app as it was
        Assert.Equal(4, _store.Writes);
    }

    [Fact]
    public async Task What_was_kept_unreadable_starts_again()
    {
        _store.Text = "{ not json";
        var captured = Captured();

        Assert.Empty(await captured.AppsAsync());
        await captured.SeenAsync("com.example.chat", "Chat", Now, null, null);
        Assert.Single(await captured.AppsAsync());
    }

    [Fact]
    public async Task What_was_kept_empty_reads_as_nothing()
    {
        _store.Text = "null";

        Assert.Empty(await Captured().AppsAsync());
    }

    [Fact]
    public async Task A_switch_says_it_changed()
    {
        var captured = Captured();
        var changes = 0;
        captured.Changed += () => changes++;

        await captured.SetRecordingAsync("com.example.bank", recording: true);

        Assert.Equal(1, changes);
    }

    private sealed class MemoryCaptureStore : ICaptureStore
    {
        public string? Text { get; set; }

        public int Writes { get; private set; }

        public Task<string?> ChangeAsync(Func<string?, string?> change)
        {
            if (change(Text) is { } next)
            {
                Text = next;
                Writes++;
            }

            return Task.FromResult(Text);
        }
    }
}
