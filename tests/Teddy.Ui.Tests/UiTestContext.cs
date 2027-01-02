using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Teddy.Contracts;
using Teddy.Contracts.Auth;
using Teddy.Contracts.Wealth;
using Teddy.Domain.Members;
using Teddy.Ui.Auth;
using Teddy.Ui.Outbox;
using Teddy.Ui.Shell;
using Teddy.Ui.Tests.Outbox;
using Teddy.Ui.Tests.Shell;

namespace Teddy.Ui.Tests;

/// <summary>
/// A bUnit context with the services the screens get in the app (AddBudgetUi), a fake API and a fake auth.js.
/// By default the device is paired and signs in as an ordinary member.
/// </summary>
public abstract class UiTestContext : BunitContext
{
    protected static readonly DateTimeOffset Now = new(2026, 12, 13, 15, 0, 0, TimeSpan.Zero);

    protected static readonly MeResponse Member = new(Guid.CreateVersion7(), "Ana", MemberRole.Member, Guid.CreateVersion7());

    /// <summary>A followed account's figures before its first record.</summary>
    protected static readonly ReturnsResponse NoReturns = new(0m, 0m, 0m, null, null, null, null, null, null);

    static UiTestContext()
    {
        // A wait for a render returns as soon as it passes; this only stops a busy CI machine from failing it (bUnit's
        // default is 1 s, which "while it saves" checks outran there: D31).
        DefaultWaitTimeout = TimeSpan.FromSeconds(10);
    }

    protected UiTestContext()
    {
        // MudBlazor calls JavaScript (popovers, scroll, resize); these tests check what is rendered, not those calls.
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddBudgetUi(new Uri("https://localhost/"));
        Clock.SetLocalTimeZone(TimeZoneInfo.Utc);
        Services.AddSingleton<TimeProvider>(Clock);
        Services.AddSingleton<IOutboxStore>(new MemoryOutboxStore { WriteFails = true }); // keeps nothing, unless a test gives one that does
        Services.AddSingleton<IDeviceMemory>(Memory);
        Services.AddScoped(_ => new HttpClient(Api) { BaseAddress = new Uri("https://localhost/") });

        Money = JSInterop.SetupModule(MoneyField.Module);
        Auth = JSInterop.SetupModule(BrowserTransport.Module);
        Auth.Setup<int>("subscribe", _ => true).SetResult(7);
        Auth.SetupVoid("unsubscribe", _ => true).SetVoidResult();
        Auth.SetupVoid("forget", _ => true).SetVoidResult();
        SignIn = Auth.Setup<AuthResult>("signIn");
        SignIn.SetResult(SignedIn());
        Api.Answer("api/me", Member);
    }

    protected FakeApi Api { get; } = new();

    /// <summary>What the device remembers between starts (D6): nothing at first.</summary>
    internal FakeDeviceMemory Memory { get; } = new();

    /// <summary>The app's clock, at <see cref="Now"/>, in UTC as the device's time zone.</summary>
    protected FakeTimeProvider Clock { get; } = new(Now);

    protected BunitJSModuleInterop Auth { get; }

    /// <summary>money.js, which an amount field calls (loose: it answers every call).</summary>
    protected BunitJSModuleInterop Money { get; }

    protected JSRuntimeInvocationHandler<AuthResult> SignIn { get; }

    protected DeviceSession Session => Services.GetRequiredService<DeviceSession>();

    /// <summary>What auth.js answers for a successful sign-in: the server's body, with an access token.</summary>
    protected static AuthResult SignedIn(string token = "access-1", bool paired = false) =>
        new(200, JsonSerializer.Serialize(new TokenResponse(token, Now.AddMinutes(15), DeviceToken: null), ContractJson.Options), paired);

    /// <summary>An access token shaped like the API's (a JWT) with this payload; only the screens read it, unsigned.</summary>
    protected static string Jwt(string payload) =>
        "header." + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(payload)).TrimEnd('=').Replace('+', '-').Replace('/', '_') + ".signature";

    protected int Calls(string function) => JSInterop.Invocations.Count(i => i.Identifier == function);

    /// <summary>An active Android device paired three days ago and used an hour ago.</summary>
    protected static DeviceResponse Device(string name, Guid? id = null) =>
        new(id ?? Guid.CreateVersion7(), name, DevicePlatform.Android, Now.AddDays(-3), Now.AddHours(-1), null, null, null, null);

    /// <summary>A button in the open dialog, once it is there.</summary>
    protected static AngleSharp.Dom.IElement DialogButtonElement(IRenderedComponent<Routes> page, string text)
    {
        page.WaitForAssertion(() => page.Find(".mud-dialog"));
        return page.FindAll(".mud-dialog button").Single(b => b.TextContent.Trim() == text);
    }

    protected static void DialogButton(IRenderedComponent<Routes> page, string text) => DialogButtonElement(page, text).Click();

    /// <summary>
    /// Finds and clicks on the renderer's own thread, so no render (a held answer landing meanwhile) can redraw the
    /// element between finding it and clicking it (bUnit then refuses the click: an event handler no longer there).
    /// </summary>
    protected static void ClickNow(IRenderedComponent<Routes> page, string selector) =>
        page.InvokeAsync(() => page.Find(selector).Click()).GetAwaiter().GetResult();

    /// <summary>
    /// Lets a held answer through and waits for <typeparamref name="TScreen"/> to render it: when it lands behind
    /// something (an editor open on another month), nothing visible changes, so the render is the only sign it did.
    /// </summary>
    protected static void Land<TScreen>(IRenderedComponent<Routes> page, TaskCompletionSource held)
        where TScreen : Microsoft.AspNetCore.Components.IComponent
    {
        var screen = page.FindComponent<TScreen>();
        var renders = screen.RenderCount;
        held.SetResult();
        screen.WaitForState(() => screen.RenderCount > renders);
    }

    /// <summary>Picks an option in the open dialog's select with this class (a MudSelect opens on mouse down).</summary>
    protected static void Choose(IRenderedComponent<Routes> page, string css, string option)
    {
        page.WaitForAssertion(() => page.Find($".mud-dialog .{css}").MouseDown());
        page.WaitForAssertion(() => page.FindAll(".mud-list-item").Single(i => i.TextContent.Trim() == option).Click());
    }

    protected static void OpenMenu(IRenderedComponent<Routes> page, string menuLabel) => page.Find($"button[aria-label='{menuLabel}']").Click();

    /// <summary>Opens the menu with this label and picks an item.</summary>
    protected static void MenuAction(IRenderedComponent<Routes> page, string menuLabel, string item)
    {
        OpenMenu(page, menuLabel);
        page.WaitForAssertion(() => MenuItem(page, item).Click());
    }

    protected static AngleSharp.Dom.IElement MenuItem(IRenderedComponent<Routes> page, string text) =>
        page.FindAll(".mud-menu-item").Single(e => e.TextContent.Trim() == text);

    /// <summary>Spanish times use non-breaking spaces ("a.\u202Fm."); assertions compare plain ones.</summary>
    protected static string Spaces(string text) => text.Replace('\u00A0', ' ').Replace('\u202F', ' ');

    /// <summary>An element's text as read: trimmed, each run of whitespace one space, Spanish spaces plain (<see cref="Spaces"/>).</summary>
    protected static string Clean(string text) => Spaces(System.Text.RegularExpressions.Regex.Replace(text.Trim(), @"\s+", " "));

    /// <summary>Waits, a couple of seconds at most, for something done off the test's thread.</summary>
    protected static async Task WaitForAsync(Func<bool> done)
    {
        for (var i = 0; i < 200 && !done(); i++)
        {
            await Task.Delay(10, Xunit.TestContext.Current.CancellationToken);
        }

        Assert.True(done());
    }
}
