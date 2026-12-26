using BudgetManager.Ui.Auth;
using BudgetManager.Ui.Capture;
using BudgetManager.Ui.Shell;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace BudgetManager.Ui.Tests.Capture;

/// <summary>
/// What the phone captures follows the device's sign-in (D7, #111): signed in, it records; signed out, for any reason,
/// it forgets and records nothing, tried again at every signed-out start. Apps are made up (D12).
/// </summary>
public class CaptureLifecycleTests : UiTestContext
{
    private readonly CapturePageTests.FakeCaptureDevice _device = new() { HasAccess = true };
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

    private IRenderedComponent<Routes> Open(string path)
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(path);
        var page = Render<Routes>();
        page.WaitForAssertion(() => page.Find(".shell-content h1"));
        return page;
    }

    private static async Task WaitForAsync(Func<bool> done)
    {
        for (var i = 0; i < 200 && !done(); i++)
        {
            await Task.Delay(10, Xunit.TestContext.Current.CancellationToken);
        }

        Assert.True(done());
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
        SignIn.SetResult(new AuthResult(401, Refused: true)); // revoked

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
        SignIn.SetResult(new AuthResult(401, Refused: true));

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
    public async Task Signed_out_for_any_reason_the_phone_forgets_and_records_nothing()
    {
        AsTheAndroidApp();
        await SeenAsync("com.example.bank", "Banco Ejemplo", "Compraste $ 9.999");
        SignIn.SetResult(new AuthResult(401)); // the phone couldn't read its token: signed out, not unpaired

        var page = Render<Routes>();

        page.WaitForAssertion(() => Assert.DoesNotContain("Banco Ejemplo", _store.Text, StringComparison.Ordinal));
        await Captured.SeenAsync(new PostedNotification("com.example.bank", "Banco Ejemplo", null, Clock.GetUtcNow(), null, null));
        Assert.Empty(await Captured.AppsAsync());
    }

    [Fact]
    public async Task What_couldnt_be_forgotten_is_forgotten_at_the_next_signed_out_start()
    {
        AsTheAndroidApp();
        await SeenAsync("com.example.bank", "Banco Ejemplo");
        _store.WriteFails = true;
        SignIn.SetResult(new AuthResult(401));
        var first = Render<Routes>();
        first.WaitForAssertion(() => Assert.Contains("No se pudieron borrar", first.Markup, StringComparison.Ordinal));
        await DisposeComponentsAsync(); // Teddy closed
        _store.WriteFails = false;

        Render<Routes>(); // Teddy opened again

        await WaitForAsync(() => !_store.Text!.Contains("Banco Ejemplo", StringComparison.Ordinal));
    }
}
