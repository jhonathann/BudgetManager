using BudgetManager.Ui.Capture;
using BudgetManager.Ui.Shell;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace BudgetManager.Ui.Tests.Capture;

/// <summary>
/// Notificaciones de bancos (D7, #111): only in the Android app; there, access to the phone's notifications, then the
/// apps that posted one, each with its switch. Apps are made up (D12).
/// </summary>
public class CapturePageTests : UiTestContext
{
    private readonly FakeCaptureDevice _device = new();

    private void AsTheAndroidApp()
    {
        Services.AddSingleton<ICaptureDevice>(_device);
        Services.AddSingleton<ICaptureStore, FakeCaptureStore>();
        Services.AddSingleton<CapturedNotifications>();
    }

    private IRenderedComponent<Routes> Open(string path = "/capture")
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(path);
        var page = Render<Routes>();
        page.WaitForAssertion(() => page.Find(".shell-content h1"));
        return page;
    }

    [Fact]
    public void In_the_web_app_it_says_it_is_in_the_android_app_and_isnt_in_the_menus()
    {
        var page = Open();

        Assert.Equal("Esto solo está en la app de Android.", page.Find(".capture-elsewhere").TextContent);
        Assert.DoesNotContain(page.FindAll(".shell-side-nav a"), a => a.TextContent.Contains("Notificaciones", StringComparison.Ordinal));
        page.Find(".shell-tabbar button.shell-link").Click();
        page.WaitForAssertion(() => page.Find(".bottom-sheet"));
        Assert.DoesNotContain(page.FindAll(".bottom-sheet nav a"), a => a.TextContent.Contains("Notificaciones", StringComparison.Ordinal));
    }

    [Fact]
    public void In_the_android_app_it_is_in_the_menus()
    {
        AsTheAndroidApp();
        var page = Open("/");

        Assert.Contains(page.FindAll(".shell-side-nav a"), a => a.TextContent.Contains("Notificaciones", StringComparison.Ordinal));
        page.Find(".shell-tabbar button.shell-link").Click();
        page.WaitForAssertion(() => page.Find(".bottom-sheet"));
        Assert.Contains(page.FindAll(".bottom-sheet nav a"), a => a.TextContent.Contains("Notificaciones", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Without_access_it_asks_for_it_and_checks_again_on_coming_back()
    {
        AsTheAndroidApp();
        var page = Open();
        page.WaitForAssertion(() => page.Find(".capture-none"));

        page.Find(".capture-give-access").Click();

        Assert.Equal(1, _device.Asked);
        _device.HasAccess = true; // given in the phone's settings
        await page.InvokeAsync(() => Services.GetRequiredService<AppFocus>().OnReturned());
        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".capture-access")));
    }

    [Fact]
    public async Task With_access_it_lists_the_apps_and_a_switch_keeps_one_s_notifications()
    {
        AsTheAndroidApp();
        _device.HasAccess = true;
        var captured = Services.GetRequiredService<CapturedNotifications>();
        await captured.SeenAsync("com.example.bank", "Banco Ejemplo", Clock.GetUtcNow(), null, null);
        await captured.SeenAsync("com.example.chat", "Chat", Clock.GetUtcNow(), null, null);
        var page = Open();
        page.WaitForAssertion(() => Assert.Equal(2, page.FindAll(".capture-app").Count));
        Assert.Empty(page.FindAll(".capture-access"));
        Assert.Equal(["No se guardan", "No se guardan"], page.FindAll(".capture-app .row-sub").Select(e => e.TextContent));

        page.FindAll(".capture-switch input")[0].Change(true); // Banco Ejemplo, first by name

        page.WaitForAssertion(() => Assert.Equal("0 guardadas", page.Find(".capture-app .row-sub").TextContent));
        await page.InvokeAsync(() => captured.SeenAsync("com.example.bank", "Banco Ejemplo", Clock.GetUtcNow(), "Compra", "Compraste $ 9.999"));
        page.WaitForAssertion(() => Assert.Equal("1 guardada", page.Find(".capture-app .row-sub").TextContent));
        await page.InvokeAsync(() => captured.SeenAsync("com.example.bank", "Banco Ejemplo", Clock.GetUtcNow(), null, null));
        page.WaitForAssertion(() => Assert.Equal("2 guardadas", page.Find(".capture-app .row-sub").TextContent));
        Assert.Equal("Guardar las notificaciones de Banco Ejemplo", page.Find(".capture-switch input").GetAttribute("aria-label"));
    }

    [Fact]
    public void While_the_apps_load_it_says_so()
    {
        AsTheAndroidApp();
        _device.HasAccess = true;
        var store = (FakeCaptureStore)Services.GetRequiredService<ICaptureStore>();
        store.Hold = new TaskCompletionSource();
        var page = Open();

        page.WaitForAssertion(() => page.Find("[aria-label='Cargando']"));
        store.Hold.SetResult();
        page.WaitForAssertion(() => page.Find(".capture-none"));
    }

    [Fact]
    public void With_no_app_seen_yet_it_says_they_will_appear()
    {
        AsTheAndroidApp();
        _device.HasAccess = true;
        var page = Open();

        page.WaitForAssertion(() => Assert.Equal("Aún no hay apps: aparecerán aquí cuando muestren una notificación.", page.Find(".capture-none").TextContent));
    }

    [Fact]
    public void The_web_apps_device_captures_nothing()
    {
        var device = new NoCaptureDevice();

        device.AskForAccess();

        Assert.Equal((false, false), (device.Available, device.HasAccess));
    }

    private sealed class FakeCaptureDevice : ICaptureDevice
    {
        public bool Available => true;

        public bool HasAccess { get; set; }

        public int Asked { get; private set; }

        public void AskForAccess() => Asked++;
    }

    private sealed class FakeCaptureStore : ICaptureStore
    {
        private string? _text;

        public TaskCompletionSource? Hold { get; set; }

        public async Task<string?> ChangeAsync(Func<string?, string?> change)
        {
            if (Hold is { } hold)
            {
                await hold.Task;
            }

            if (change(_text) is { } next)
            {
                _text = next;
            }

            return _text;
        }
    }
}
