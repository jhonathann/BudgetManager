using Microsoft.Extensions.DependencyInjection;
using Teddy.Ui.Auth;
using Teddy.Ui.Shell;

namespace Teddy.Ui.Tests.Shell;

public class UiServicesTests
{
    [Fact]
    public void The_screens_call_the_api_at_the_address_the_host_gives()
    {
        using var services = new ServiceCollection().AddBudgetUi(new Uri("https://budget.example/")).BuildServiceProvider();
        using var scope = services.CreateScope();

        Assert.Equal(new Uri("https://budget.example/"), scope.ServiceProvider.GetRequiredService<HttpClient>().BaseAddress);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_browser_remembers_in_localstorage_unless_the_app_says_where_whichever_it_registers_first(bool appFirst)
    {
        var site = new Uri("https://budget.example/");
        var app = appFirst
            ? new ServiceCollection().AddAppMemory<FakeDeviceMemory>().AddBudgetUi(site)
            : new ServiceCollection().AddBudgetUi(site).AddAppMemory<FakeDeviceMemory>();
        var browser = new ServiceCollection().AddBudgetUi(site);

        Assert.Equal(typeof(FakeDeviceMemory), Assert.Single(app, s => s.ServiceType == typeof(IDeviceMemory)).ImplementationType);
        Assert.Equal(typeof(BrowserMemory), Assert.Single(browser, s => s.ServiceType == typeof(IDeviceMemory)).ImplementationType);
    }

    [Fact]
    public void A_browser_signs_in_through_auth_js_unless_the_app_says_otherwise()
    {
        var services = new ServiceCollection().AddBudgetUi(new Uri("https://budget.example/"));

        Assert.Equal(typeof(BrowserTransport), services.Single(s => s.ServiceType == typeof(ISessionTransport)).ImplementationType);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_app_signs_in_its_own_way_whichever_it_registers_first_with_one_turn_and_store_for_the_device(bool appFirst)
    {
        var services = new ServiceCollection();
        if (appFirst)
        {
            services.AddAppSession<MemoryTokenStore>().AddBudgetUi(new Uri("https://budget.example/"));
        }
        else
        {
            services.AddBudgetUi(new Uri("https://budget.example/")).AddAppSession<MemoryTokenStore>();
        }

        await using var provider = services.BuildServiceProvider();
        await using var one = provider.CreateAsyncScope();
        await using var other = provider.CreateAsyncScope();

        Assert.IsType<AppTransport>(one.ServiceProvider.GetRequiredService<ISessionTransport>());
        Assert.Same(one.ServiceProvider.GetRequiredService<DeviceTurn>(), other.ServiceProvider.GetRequiredService<DeviceTurn>());
        Assert.Same(one.ServiceProvider.GetRequiredService<IDeviceTokenStore>(), other.ServiceProvider.GetRequiredService<IDeviceTokenStore>());
    }

    [Fact]
    public void An_app_that_installs_its_updates_gets_its_installer_and_githubs_releases_one_for_the_device()
    {
        using var services = new ServiceCollection().AddBudgetUi(new Uri("https://budget.example/"))
            .AddAppUpdates<Updates.FakeInstaller>().BuildServiceProvider();

        Assert.IsType<Updates.FakeInstaller>(services.GetRequiredService<Teddy.Ui.Updates.IAppInstaller>());
        Assert.Same(services.GetRequiredService<Teddy.Ui.Updates.Releases>(), services.GetRequiredService<Teddy.Ui.Updates.Releases>());
    }

    [Fact]
    public void A_new_movement_asked_from_outside_is_one_for_the_app_whatever_the_screens_container()
    {
        // #126: Android asks the app's own container, before any screens exist; the screens' container must see that one.
        using var services = new ServiceCollection().AddBudgetUi(new Uri("https://budget.example/")).BuildServiceProvider();
        using var screens = services.CreateScope();

        Assert.Same(services.GetRequiredService<Teddy.Ui.Movements.NewMovementLaunch>(),
            screens.ServiceProvider.GetRequiredService<Teddy.Ui.Movements.NewMovementLaunch>());
        Assert.Same(services.GetRequiredService<Teddy.Ui.Auth.PairingLaunch>(), // likewise a pairing link (#122)
            screens.ServiceProvider.GetRequiredService<Teddy.Ui.Auth.PairingLaunch>());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_app_that_captures_notifications_brings_its_device_and_store_whichever_it_registers_first(bool appFirst)
    {
        // D7, #111: the Android app's; the web app's device captures nothing.
        var site = new Uri("https://budget.example/");
        var app = appFirst
            ? new ServiceCollection().AddAppCapture<Teddy.Ui.Tests.Capture.FakeCaptureDevice, Teddy.Ui.Tests.Capture.MemoryCaptureStore>().AddBudgetUi(site)
            : new ServiceCollection().AddBudgetUi(site).AddAppCapture<Teddy.Ui.Tests.Capture.FakeCaptureDevice, Teddy.Ui.Tests.Capture.MemoryCaptureStore>();
        app.AddSingleton(TimeProvider.System);
        using var provider = app.BuildServiceProvider();

        Assert.IsType<Teddy.Ui.Tests.Capture.FakeCaptureDevice>(provider.GetRequiredService<Teddy.Ui.Capture.ICaptureDevice>());
        Assert.IsType<Teddy.Ui.Tests.Capture.MemoryCaptureStore>(provider.GetRequiredService<Teddy.Ui.Capture.ICaptureStore>());
        Assert.NotNull(provider.GetRequiredService<Teddy.Ui.Capture.CapturedNotifications>());
        Assert.IsType<Teddy.Ui.Capture.NoCaptureDevice>(new ServiceCollection().AddBudgetUi(site).BuildServiceProvider()
            .GetRequiredService<Teddy.Ui.Capture.ICaptureDevice>());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_app_with_parts_of_its_own_shows_them_in_the_look_chosen(bool appFirst)
    {
        // #212: the Android app's; a browser has only the page.
        var site = new Uri("https://budget.example/");
        var app = appFirst
            ? new ServiceCollection().AddAppTheme<FakeDeviceTheme>().AddBudgetUi(site)
            : new ServiceCollection().AddBudgetUi(site).AddAppTheme<FakeDeviceTheme>();

        Assert.IsType<FakeDeviceTheme>(app.BuildServiceProvider().GetRequiredService<IDeviceTheme>());
        Assert.IsType<NoDeviceTheme>(new ServiceCollection().AddBudgetUi(site).BuildServiceProvider().GetRequiredService<IDeviceTheme>());
    }

    [Fact]
    public void The_web_app_installs_no_updates_of_its_own()
    {
        var services = new ServiceCollection().AddBudgetUi(new Uri("https://budget.example/"));

        Assert.DoesNotContain(services, s => s.ServiceType == typeof(Teddy.Ui.Updates.IAppInstaller));
    }
}
