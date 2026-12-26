using BudgetManager.Ui.Auth;
using BudgetManager.Ui.Capture;
using BudgetManager.Ui.Shell;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace BudgetManager.Ui.Tests.Capture;

/// <summary>
/// Notificaciones de bancos (D7, #111): only in the Android app; there, access to the phone's notifications, then the
/// apps that posted one, each with its switch; signing in records, signing out forgets. Apps are made up (D12).
/// </summary>
public class CapturePageTests : UiTestContext
{
    private readonly FakeCaptureDevice _device = new();
    private readonly MemoryCaptureStore _store = new();

    private CapturedNotifications Captured => Services.GetRequiredService<CapturedNotifications>();

    private void AsTheAndroidApp()
    {
        Services.AddSingleton<ICaptureDevice>(_device);
        Services.AddSingleton<ICaptureStore>(_store);
    }

    private async Task SeenAsync(string app, string label, string? text = null)
    {
        await Captured.ResumeAsync(); // signed in
        await Captured.SeenAsync(new PostedNotification(app, label, null, Clock.GetUtcNow(), null, text));
    }

    private IRenderedComponent<Routes> Open(string path = "/capture")
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(path);
        var page = Render<Routes>();
        page.WaitForAssertion(() => page.Find(".shell-content h1"));
        return page;
    }

    private static List<string> Names(IRenderedComponent<Routes> page) => [.. page.FindAll(".capture-app-name").Select(e => e.TextContent)];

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
    public async Task With_access_it_lists_the_apps_with_their_package_and_a_switch_keeps_one_s_notifications()
    {
        AsTheAndroidApp();
        _device.HasAccess = true;
        await SeenAsync("com.example.bank", "Banco Ejemplo");
        await SeenAsync("com.example.chat", "Chat");
        var page = Open();
        page.WaitForAssertion(() => Assert.Equal(2, page.FindAll(".capture-app").Count));
        Assert.Empty(page.FindAll(".capture-access"));
        Assert.Equal(["com.example.bank", "com.example.chat"], page.FindAll(".capture-app-package").Select(e => e.TextContent));
        Assert.Equal(["No se guardan", "No se guardan"], page.FindAll(".capture-app-kept").Select(e => e.TextContent));
        Assert.Contains("también tus otros mensajes", page.Find(".capture-whole-app").TextContent, StringComparison.Ordinal);

        page.FindAll(".capture-switch input")[0].Change(true); // Banco Ejemplo, first by name

        page.WaitForAssertion(() => Assert.Equal("0 guardadas", page.Find(".capture-app-kept").TextContent));
        await page.InvokeAsync(() => SeenAsync("com.example.bank", "Banco Ejemplo", "Compraste $ 9.999"));
        page.WaitForAssertion(() => Assert.Equal("1 guardada", page.Find(".capture-app-kept").TextContent));
        await page.InvokeAsync(() => SeenAsync("com.example.bank", "Banco Ejemplo"));
        page.WaitForAssertion(() => Assert.Equal("2 guardadas", page.Find(".capture-app-kept").TextContent));
        Assert.Equal("Guardar las notificaciones de Banco Ejemplo", page.Find(".capture-switch input").GetAttribute("aria-label"));
    }

    [Fact]
    public async Task Rows_keep_their_place_while_it_is_open_and_apps_seen_meanwhile_go_at_the_end()
    {
        AsTheAndroidApp();
        _device.HasAccess = true;
        foreach (var (app, label) in new[] { ("a", "Alfa"), ("b", "Banco"), ("c", "Chat") })
        {
            await SeenAsync(app, label);
        }

        var page = Open();
        page.WaitForAssertion(() => Assert.Equal(["Alfa", "Banco", "Chat"], Names(page)));

        page.FindAll(".capture-switch input")[1].Change(true); // Banco: switched on, but it stays second
        await page.InvokeAsync(() => SeenAsync("d", "Aaa nueva")); // first by name, yet it goes at the end

        page.WaitForAssertion(() => Assert.Equal(["Alfa", "Banco", "Chat", "Aaa nueva"], Names(page)));
        Assert.Equal("0 guardadas", page.FindAll(".capture-app-kept")[1].TextContent);
    }

    [Fact]
    public async Task Changes_from_outside_the_screens_thread_are_shown()
    {
        AsTheAndroidApp();
        _device.HasAccess = true;
        var page = Open();
        page.WaitForAssertion(() => page.Find(".capture-none"));

        await Task.Run(() => SeenAsync("com.example.bank", "Banco Ejemplo"), Xunit.TestContext.Current.CancellationToken); // Android's listener

        page.WaitForAssertion(() => Assert.Equal(["Banco Ejemplo"], Names(page)));
    }

    [Fact]
    public async Task A_switch_that_couldnt_be_saved_says_so_and_shows_what_is_kept()
    {
        AsTheAndroidApp();
        _device.HasAccess = true;
        await SeenAsync("com.example.bank", "Banco Ejemplo");
        var page = Open();
        page.WaitForAssertion(() => page.Find(".capture-app"));
        _store.WriteFails = true;

        page.Find(".capture-switch input").Change(true);

        page.WaitForAssertion(() => Assert.Contains("No se pudo guardar el cambio.", page.Markup, StringComparison.Ordinal));
        Assert.Equal("No se guardan", page.Find(".capture-app-kept").TextContent);
    }

    [Fact]
    public void While_the_apps_load_it_says_so()
    {
        AsTheAndroidApp();
        _device.HasAccess = true;
        var page = Open("/");
        _store.Hold = new TaskCompletionSource();
        Services.GetRequiredService<NavigationManager>().NavigateTo("/capture");

        page.WaitForAssertion(() => page.Find("[aria-label='Cargando']"));
        _store.Hold.SetResult();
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
    public async Task Once_the_device_is_signed_in_the_phone_records()
    {
        AsTheAndroidApp();
        Open("/"); // signs in

        await Captured.SeenAsync(new PostedNotification("com.example.bank", "Banco Ejemplo", null, Clock.GetUtcNow(), null, null));

        Assert.Single(await Captured.AppsAsync());
    }

    [Fact]
    public async Task A_device_the_server_refuses_forgets_what_the_phone_captured_and_records_nothing_more()
    {
        AsTheAndroidApp();
        await SeenAsync("com.example.bank", "Banco Ejemplo", "Compraste $ 9.999");
        SignIn.SetResult(new AuthResult(401, "")); // revoked

        var page = Render<Routes>(); // to the pairing screen

        page.WaitForAssertion(() => Assert.Equal("Vincular este dispositivo", page.Find("h1").TextContent));
        page.WaitForAssertion(() => Assert.DoesNotContain("Banco Ejemplo", _store.Text, StringComparison.Ordinal));
        await Captured.SeenAsync(new PostedNotification("com.example.bank", "Banco Ejemplo", null, Clock.GetUtcNow(), null, null));
        Assert.Empty(await Captured.AppsAsync());
    }

    [Fact]
    public async Task A_device_refused_that_cant_forget_what_it_captured_says_so()
    {
        AsTheAndroidApp();
        await SeenAsync("com.example.bank", "Banco Ejemplo");
        _store.WriteFails = true;
        SignIn.SetResult(new AuthResult(401, ""));

        var page = Render<Routes>();

        page.WaitForAssertion(() => Assert.Contains("No se pudieron borrar las notificaciones guardadas en este dispositivo.", page.Markup, StringComparison.Ordinal));
    }

    [Fact]
    public void A_device_that_cant_resume_recording_still_opens()
    {
        AsTheAndroidApp();
        _store.WriteFails = true;

        var page = Open("/");

        Assert.NotNull(page.Find(".shell-content h1"));
    }

    [Fact]
    public async Task The_web_apps_device_and_store_capture_nothing()
    {
        var device = new NoCaptureDevice();

        device.AskForAccess();

        Assert.Equal((false, false), (device.Available, device.HasAccess));
        Assert.Null(await new NoCaptureStore().ChangeAsync(_ => "x"));
    }

    private sealed class FakeCaptureDevice : ICaptureDevice
    {
        public bool Available => true;

        public bool HasAccess { get; set; }

        public int Asked { get; private set; }

        public void AskForAccess() => Asked++;
    }
}
