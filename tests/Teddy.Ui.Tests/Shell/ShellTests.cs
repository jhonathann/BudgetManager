using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Teddy.Contracts.Auth;
using Teddy.Domain.Members;
using Teddy.Ui.Shell;

namespace Teddy.Ui.Tests.Shell;

/// <summary>The app's frame (#91): the sidebar on wide screens, the bottom tabs and "Más" on phones (budget.css shows one).</summary>
public class ShellTests : UiTestContext
{
    private static readonly MeResponse Admin = Member with { Role = MemberRole.Admin };

    [Fact]
    public void The_not_found_page_links_back_home()
    {
        var page = Render<NotFound>();

        Assert.Equal("Página no encontrada", page.Find("h1").TextContent);
        Assert.Equal(("./", "Volver al inicio"), (page.Find("a").GetAttribute("href"), page.Find("a").TextContent.Trim())); // the app's home, as the sidebar's Inicio
    }

    [Fact]
    public void An_empty_list_says_its_words_under_its_screen_s_icon_which_says_nothing_more()
    {
        var empty = Render<EmptyState>(p => p
            .Add(e => e.Screen, ShellLinks.Income)
            .AddChildContent("No hay ingresos en este mes."));

        Assert.Equal("No hay ingresos en este mes.", empty.Find(".empty-state .empty").TextContent); // #127: what the screens' tests read
        Assert.Equal("true", empty.Find(".empty-state-icon").GetAttribute("aria-hidden"));
        var drawn = Render<MudBlazor.MudIcon>(p => p.Add(i => i.Icon, ShellLinks.Income.Icon)).Find("svg").InnerHtml;
        Assert.Equal(drawn, empty.Find(".empty-state-icon svg").InnerHtml); // the screen's own icon
    }

    [Fact]
    public async Task The_layout_has_the_sidebar_the_screen_and_the_bottom_tabs()
    {
        await Session.StartAsync();

        var layout = Render<MainLayout>(p => p.Add(l => l.Body, (RenderFragment)(b => b.AddContent(0, "Contenido"))));

        Assert.Equal("Teddy", layout.Find(".shell-brand").TextContent.Trim());
        var logo = layout.Find(".shell-brand .shell-logo img");
        Assert.Equal(("_content/Teddy.Ui/teddy-96.png", ""), (logo.GetAttribute("src"), logo.GetAttribute("alt"))); // decorative: the name is beside it
        Assert.Equal(["Inicio", "Movimientos", "Ingresos", "Presupuesto", "Resumen", "Patrimonio", "Categorías", "Mi perfil"], Texts(layout, ".shell-sidebar nav a"));
        Assert.Equal("Ana", layout.Find(".shell-sidebar .shell-user-name").TextContent);
        Assert.NotNull(layout.Find(".shell-sidebar .shell-user button[aria-label='Cerrar sesión']"));
        Assert.Equal("Contenido", layout.Find("main .shell-content").TextContent.Trim());
        Assert.Equal(["Inicio", "Movimientos", "", "Presupuesto", "Más"], Texts(layout, ".shell-tabbar > *"));
        Assert.Equal("Nuevo movimiento", layout.Find(".shell-tabbar .shell-fab").GetAttribute("aria-label"));
        Assert.Equal("dialog", layout.Find(".shell-tabbar button.shell-link").GetAttribute("aria-haspopup")); // «Más»
    }

    [Fact]
    public async Task Admins_also_see_familia()
    {
        Api.Answer("api/me", Admin);
        await Session.StartAsync();

        var layout = Render<MainLayout>(p => p.Add(l => l.Body, (RenderFragment)(_ => { })));

        Assert.Equal("Familia", Texts(layout, ".shell-sidebar nav a")[^1]);
    }

    [Theory]
    [InlineData("/", "Inicio")]
    [InlineData("/movements?mes=2026-11", "Movimientos")]
    [InlineData("/budget", "Presupuesto")]
    public void The_screen_on_view_is_marked_current_in_the_sidebar_and_the_tabs(string path, string current)
    {
        var app = Open(path);

        Assert.Equal([current], Texts(app, ".shell-sidebar a[aria-current='page']"));
        Assert.Equal([current], Texts(app, ".shell-tabbar a[aria-current='page']"));
        Assert.Equal([current, current], Texts(app, ".shell-link.active"));
    }

    [Theory]
    [InlineData("/income", true)]
    [InlineData("/categories", true)]
    [InlineData("/profile", true)]
    [InlineData("/", false)]
    [InlineData("/budget", false)]
    public void Mas_looks_current_on_the_screens_it_holds(string path, bool current)
    {
        var app = Open(path);

        Assert.Equal(current, app.Find(".shell-tabbar button.shell-link").ClassList.Contains("active"));
        Assert.DoesNotContain(app.FindAll(".shell-tabbar [aria-current]"), e => e.TextContent.Contains("Más", StringComparison.Ordinal)); // a button, not a page
    }

    [Fact]
    public void Moving_to_another_screen_moves_the_mark()
    {
        var app = Open("/");

        Services.GetRequiredService<NavigationManager>().NavigateTo("/income");

        app.WaitForAssertion(() => Assert.Equal(["Ingresos"], Texts(app, ".shell-sidebar a[aria-current='page']")));
        Assert.True(app.Find(".shell-tabbar button.shell-link").ClassList.Contains("active"));
    }

    [Fact]
    public void Mas_opens_a_sheet_with_the_other_screens_and_who_is_signed_in()
    {
        var app = Open("/");

        OpenMore(app);

        Assert.Equal(["Ingresos", "Resumen", "Patrimonio", "Categorías", "Mi perfil"], Texts(app, ".bottom-sheet nav a")); // Familia: admins only
        Assert.Equal("Ana", app.Find(".bottom-sheet .shell-user-name").TextContent);
        Assert.Contains("Cerrar sesión", app.Find(".bottom-sheet .sheet-account button").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void An_admin_s_sheet_also_has_familia()
    {
        Api.Answer("api/me", Admin);
        var app = Open("/");

        OpenMore(app);

        Assert.Equal(["Ingresos", "Resumen", "Patrimonio", "Categorías", "Mi perfil", "Familia"], Texts(app, ".bottom-sheet nav a"));
    }

    [Fact]
    public void Picking_a_screen_in_the_sheet_closes_it()
    {
        var app = Open("/");
        OpenMore(app);

        app.FindAll(".bottom-sheet nav a").Single(a => a.TextContent.Trim() == "Categorías").Click(); // the browser follows the link

        app.WaitForAssertion(() => Assert.Empty(app.FindAll(".bottom-sheet")));
    }

    [Fact]
    public void The_name_of_who_is_signed_in_opens_their_profile_and_closes_the_sheet()
    {
        var app = Open("/");
        Assert.Equal(("profile", "Ana: Mi perfil"), Name(app, ".shell-sidebar"));
        OpenMore(app);
        Assert.Equal(("profile", "Ana: Mi perfil"), Name(app, ".bottom-sheet"));

        app.Find(".bottom-sheet .shell-user-link").Click(); // the browser follows the link

        app.WaitForAssertion(() => Assert.Empty(app.FindAll(".bottom-sheet")));

        static (string?, string?) Name(IRenderedComponent<IComponent> app, string place)
        {
            var link = app.Find($"{place} .shell-user-link");
            return (link.GetAttribute("href"), link.GetAttribute("aria-label"));
        }
    }

    [Fact]
    public void Signing_out_from_the_sheet_closes_it_and_asks_first()
    {
        var app = Open("/");
        OpenMore(app);

        app.Find(".bottom-sheet .sheet-account button").Click();

        app.WaitForAssertion(() => Assert.Contains("¿Cerrar sesión?", app.Find(".mud-dialog").TextContent, StringComparison.Ordinal));
        Assert.Empty(app.FindAll(".bottom-sheet"));
        DialogButton(app, "Cancelar");
        app.WaitForAssertion(() => Assert.Empty(app.FindAll(".mud-dialog")));
        Assert.Equal(Teddy.Ui.Auth.SessionState.SignedIn, Session.State);
    }

    [Theory]
    [InlineData("/", "Hola, Ana")]
    [InlineData("/no-existe", "Página no encontrada")]
    public void The_router_shows_each_path_inside_the_layout(string path, string heading)
    {
        var app = Open(path);

        Assert.Equal(heading, app.Find(".shell-content h1").TextContent);
        Assert.NotNull(app.Find(".shell-sidebar"));
    }

    [Theory]
    [InlineData("", "", true)]
    [InlineData("", "movements", false)]
    [InlineData("members", "members", true)]
    [InlineData("members", "members/x", true)]
    [InlineData("members", "membersx", false)]
    [InlineData("members", "", false)]
    public void A_link_is_current_on_its_screen_and_the_ones_under_it(string href, string path, bool current) =>
        Assert.Equal(current, new ShellLink(href, "", "").IsAt(path));

    [Theory]
    [InlineData("Ana", "A")]
    [InlineData("álvaro", "Á")]
    [InlineData("\U0001F33B Abuela", "\U0001F33B")] // a sunflower: two chars, one character
    public void The_avatar_shows_the_first_character_of_the_name(string name, string initial) =>
        Assert.Equal(initial, Render<Avatar>(p => p.Add(a => a.Name, name)).Find(".shell-avatar").TextContent);

    private IRenderedComponent<Routes> Open(string path)
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(path);
        var app = Render<Routes>();
        app.WaitForAssertion(() => app.Find(".shell-content h1"));
        return app;
    }

    private static void OpenMore(IRenderedComponent<Routes> app)
    {
        app.Find(".shell-tabbar button.shell-link").Click();
        app.WaitForAssertion(() => app.Find(".bottom-sheet"));
    }

    private static List<string> Texts(IRenderedComponent<IComponent> component, string css) =>
        [.. component.FindAll(css).Select(e => e.TextContent.Trim())];

    [Fact]
    public void A_screens_tab_title_is_its_name_then_teddy()
    {
        var head = Render<Microsoft.AspNetCore.Components.Web.HeadOutlet>();

        Render<ScreenTitle>(p => p.Add(t => t.Name, "Inicio"));

        head.WaitForAssertion(() => Assert.Equal("Inicio · Teddy", head.Find("title").TextContent));
    }

    [Theory]
    [InlineData("Web")]
    [InlineData("Android")]
    public void A_page_resizes_for_the_phones_keyboard_so_a_form_stays_above_it(string app)
    {
        // #136: by default a browser lays the keyboard over the page, hiding a sheet's lower half (its «Agregar»); the
        // page resizing instead lets the sheet fit above the keyboard (a dialog is capped at the visible height).
        var page = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, app, "index.html"));

        Assert.Matches("<meta name=\"viewport\" content=\"[^\"]*\\binteractive-widget=resizes-content\\b", page);
        Assert.Contains("<script src=\"_content/Teddy.Ui/keyboard.js\"></script>", page, StringComparison.Ordinal); // #143: the field stays in view; #139: the tabs step aside
    }

    [Theory]
    [InlineData("Web")]
    [InlineData("Android")]
    public void A_page_applies_the_look_chosen_on_the_device_before_showing_anything(string app)
    {
        // #212: in the <head>, after the tags it reads (the browser's bar), and not deferred: the loading screen comes in it.
        var page = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, app, "index.html"));

        Assert.Matches("(?s)<meta name=\"color-scheme\".*<script src=\"_content/Teddy.Ui/theme.js\"></script>[^\n]*\n</head>", page.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void The_android_app_s_own_parts_go_with_the_look_chosen()
    {
        // #212: the look chosen reaches Android, and the bars' icons follow a change while open (MAUI sets them only at
        // the start), or they would be white on the light page.
        var program = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Android", "MauiProgram.cs.txt"));
        var activity = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Android", "MainActivity.cs.txt"));
        var theme = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Android", "AndroidTheme.cs.txt"));
        var app = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Android", "App.cs.txt"));

        Assert.Contains("builder.Services.AddAppTheme<Shell.AndroidTheme>();", program[..program.IndexOf("#if DEBUG", StringComparison.Ordinal)], StringComparison.Ordinal); // in both builds
        Assert.Matches(@"SetApplicationNightMode\(\(int\)\(choice switch\s*\{\s*ThemeChoice\.Light => UiNightMode\.No,\s*ThemeChoice\.Dark => UiNightMode\.Yes,\s*_ => UiNightMode\.Auto,", theme); // D28: Auto is as the phone is set
        Assert.Matches(@"CreateWindow\([^)]*\)\s*\{\s*(//[^\n]*\s*)*\(\(IApplication\)this\)\.ThemeChanged\(\);", app); // a window opened after the phone changed with none open
        Assert.Matches(@"override void OnConfigurationChanged[^}]*!= UiMode\.NightYes;[^}]*AppearanceLightStatusBars = light;\s*bars\.AppearanceLightNavigationBars = light;", activity);
        Assert.Contains("ConfigChanges.UiMode", activity, StringComparison.Ordinal); // the window stays: nothing typed is lost
        Assert.Contains("NavigationBarContrastEnforced = false;", activity, StringComparison.Ordinal);
    }

    [Fact]
    public void The_android_apps_window_resizes_for_the_keyboard_rather_than_panning()
    {
        // Panning only moves the focused field into view, so the keyboard still hid the form's buttons (#136). MAUI sets
        // the window's mode again when it starts, from the app's own setting: that is the one that counts.
        var app = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Android", "App.cs.txt"));

        Assert.Matches(@"UseWindowSoftInputModeAdjust\(\s*this\.On<[^>]*Android>\(\),\s*[\w.]*WindowSoftInputModeAdjust\.Resize\)", app);
    }

    [Fact]
    public void On_phones_a_sheet_is_never_taller_than_the_room_above_the_keyboard()
    {
        // #143: capped by its container, which follows the keyboard at once (MudBlazor's 100dvh cap lags behind it, and a
        // field low in the form, Comercio or Nota, ended up hidden).
        var css = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Theme", "budget.css"));

        var rule = System.Text.RegularExpressions.Regex.Match(css, @"\.mud-dialog\.sheet-dialog \{[^}]*max-height: 100%;");

        Assert.True(rule.Success);
        Assert.StartsWith("@media (max-width: 859.98px) {", css[css.LastIndexOf("@media", rule.Index, StringComparison.Ordinal)..], StringComparison.Ordinal); // phones only
    }

    [Fact]
    public void On_phones_a_field_brought_into_view_stays_clear_of_the_bars_at_the_bottom()
    {
        // With the page resized for the keyboard (#136) the tabs, a screen's pinned actions and the new-version bar sit
        // just above it: the page keeps their height free when it scrolls a field into view.
        var css = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Theme", "budget.css"));

        Assert.Matches(@"html \{\s*scroll-padding-bottom: var\(--tabbar-h\);", css);
        Assert.Matches(@"html:has\(\.update-bar:not\(\[hidden\]\)\):not\(:has\(\.pinned-actions\)\) \{\s*scroll-padding-bottom: calc\(var\(--tabbar-h\) \+ var\(--update-bar-room\)\);", css); // pinned actions hide the bar
        Assert.Matches(@"html:has\(\.pinned-actions\) \{\s*scroll-padding-bottom: calc\(96px \+ env\(safe-area-inset-bottom\)\);", css);
        Assert.Matches(@"html:has\(\.pinned-actions \.general-error\) \{\s*scroll-padding-bottom: calc\(200px \+ env\(safe-area-inset-bottom\)\);", css);
    }

    [Fact]
    public void The_android_icons_shortcut_opens_its_relay_which_asks_the_app_for_a_new_movement_as_the_widget_does()
    {
        // #126: the shortcut names the relay (NewMovementRelayActivity) and the app; both must match, or a long press on
        // Teddy opens nothing. The relay and the widget ask with the activity's own intent; leaving Teddy drops a request.
        var activity = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Android", "MainActivity.cs.txt"));
        var relay = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Android", "NewMovementRelayActivity.cs.txt"));
        var widget = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Android", "NewMovementWidget.cs.txt"));
        var shortcuts = System.Xml.Linq.XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Android", "shortcuts.xml"));
        var project = System.Xml.Linq.XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Android", "Teddy.Mobile.csproj"));
        System.Xml.Linq.XNamespace android = "http://schemas.android.com/apk/res/android";
        var intent = shortcuts.Descendants("intent").Single();

        Assert.Contains($"ActivityName = \"{intent.Attribute(android + "targetClass")!.Value}\"", relay, StringComparison.Ordinal);
        Assert.Contains("Name = ActivityName", relay, StringComparison.Ordinal);
        Assert.Equal(project.Descendants("ApplicationId").Single(e => e.Parent!.Attribute("Condition") is null).Value, intent.Attribute(android + "targetPackage")!.Value); // Teddy's (a debug build is «Teddy dev»)
        Assert.Contains("StartActivity(MainActivity.NewMovementIntent(this))", relay, StringComparison.Ordinal);
        Assert.Contains("PendingIntent.GetActivity(context, 0, MainActivity.NewMovementIntent(context),", widget, StringComparison.Ordinal);
        Assert.Contains(".SetAction(NewMovement)", activity, StringComparison.Ordinal);
        Assert.Matches(@"protected override void OnStop\(\)\s*\{\s*base\.OnStop\(\);\s*if \(_newest == this\)\s*\{\s*Launch\.Drop\(\);\s*Pairing\.Drop\(\);", activity);
        Assert.Matches(@"protected override void OnCreate\(Bundle\? savedInstanceState\)\s*\{[^}]*Launch\.ForgetScreens\(\);\s*Pairing\.ForgetScreens\(\);\s*_newest = this;[^}]*\{\s*HandOver\(Intent\);\s*\}\s*base\.OnCreate\(savedInstanceState\);", activity); // #142, both before the window's screens
        var app = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Android", "App.cs.txt"));
        Assert.Contains("window.Destroying += (_, _) => screens.Handler?.DisconnectHandler();", app, StringComparison.Ordinal); // #142: a closed window's screens go with it
        Assert.Contains("if (IPlatformApplication.Current!.Services.GetRequiredService<NewMovementLaunch>().Waiting)", app, StringComparison.Ordinal); // opened by the widget: on Movimientos
        Assert.Contains("screens.StartPath = \"/\" + ShellLinks.Movements.Href;", app, StringComparison.Ordinal);
        Assert.Contains("LaunchMode = LaunchMode.SingleTop", activity, StringComparison.Ordinal); // taken in OnNewIntent
        Assert.Contains("[Activity(Name = ActivityName,", activity, StringComparison.Ordinal);
        Assert.Contains("ActivityName = \"crc6417984e63e05fd6c8.MainActivity\"", activity, StringComparison.Ordinal); // the icon's
    }

    [Fact]
    public void The_android_app_opens_only_the_site_s_pairing_links_and_hands_them_to_the_screens()
    {
        // #122: the activity takes https://<the site>/pair and nothing else, and passes it to the app as the widget does.
        var activity = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Android", "PairingLinkActivity.cs.txt"));
        var main = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Android", "MainActivity.cs.txt"));
        var program = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Android", "MauiProgram.cs.txt"));

        Assert.Single(System.Text.RegularExpressions.Regex.Matches(activity, @"\[IntentFilter\("));
        Assert.Contains("[IntentFilter([Intent.ActionView], AutoVerify = true, Categories = [Intent.CategoryDefault, Intent.CategoryBrowsable],", activity, StringComparison.Ordinal);
        Assert.Contains("DataScheme = \"https\", DataHost = MauiProgram.Site, DataPath = PairingLink.Route)]", activity, StringComparison.Ordinal);
        Assert.Contains("StartActivity(MainActivity.PairingIntent(this, Intent?.Data));", activity, StringComparison.Ordinal);
        Assert.Contains("new($\"https://{Site}/\")", program, StringComparison.Ordinal); // the same site as the API and the QR
        Assert.Contains(".SetAction(Pair).SetData(link).AddFlags(ActivityFlags.NewTask)", main, StringComparison.Ordinal);
        Assert.Matches(@"case Pair:\s*Pairing\.Open\(intent\.DataString\);", main);
    }

    [Fact]
    public void The_android_widget_names_its_own_layout_and_button()
    {
        // #126: the widget finds its layout and button by name (NewMovementWidget); a name that doesn't match draws nothing.
        var widget = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Android", "NewMovementWidget.cs.txt"));
        var layout = System.Xml.Linq.XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Android", "layout", "new_movement_widget.xml"));
        System.Xml.Linq.XNamespace android = "http://schemas.android.com/apk/res/android";
        var name = System.Text.RegularExpressions.Regex.Match(widget, "Layout = \"([a-z_]+)\"").Groups[1].Value;
        var button = System.Text.RegularExpressions.Regex.Match(widget, "Button = \"([a-z_]+)\"").Groups[1].Value;

        Assert.Equal("new_movement_widget", name); // the layout file's own name
        Assert.Contains(layout.Descendants(), e => e.Attribute(android + "id")?.Value == $"@+id/{button}");
        Assert.Contains("GetIdentifier(Layout, \"layout\",", widget, StringComparison.Ordinal);
        Assert.Contains("GetIdentifier(Button, \"id\",", widget, StringComparison.Ordinal);
    }

    [Fact]
    public void A_release_of_the_android_app_has_its_updates_and_shows_their_bar()
    {
        // D33: updates are how a fix reaches the phones; only «Teddy dev» (a debug build, #147) goes without. CI builds
        // Release only, so a registration on the wrong side of the #if would ship a Teddy without updates unseen.
        var program = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Android", "MauiProgram.cs.txt"));
        var app = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Android", "App.cs.txt"));

        Assert.Matches(@"#if DEBUG\s*builder\.Services\.AddBlazorWebViewDeveloperTools\(\);\s*#else\s*(//[^\n]*\s*)*builder\.Services\.AddAppUpdates<Updates\.AndroidInstaller>\(\);\s*#endif", program); // and the web view's developer tools only in Debug
        Assert.Matches(@"if \(IPlatformApplication\.Current!\.Services\.GetService<IAppInstaller>\(\) is not null\)\s*\{\s*screens\.RootComponents\.Add\(new RootComponent \{ Selector = ""#update-bar"", ComponentType = typeof\(UpdateBar\) \}\);", app);
    }

    [Fact]
    public void The_screens_open_dialogs_only_through_the_apps_own_way()
    {
        // #142 (AppDialogs): a dialog opened otherwise would get MudBlazor's own rule, and be closed again on the first
        // change of the address's query (a screen writing its month), the widget's form included.
        var sources = Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "UiSource"), "*.*", SearchOption.AllDirectories)
            .Select(f => (Name: Path.GetFileName(f), Text: File.ReadAllText(f)))
            .ToList();

        Assert.Contains(sources, f => f.Name == "AppDialogs.cs"); // the sources, found
        Assert.All(sources.Where(f => f.Name != "AppDialogs.cs"), f =>
        {
            Assert.DoesNotMatch(@"\.Show(Async|MessageBoxAsync)\b", f.Text); // through AppDialogs' AskAsync, OpenAsync, ConfirmAsync
            Assert.DoesNotMatch(@"<MudDialog\b[^>]*\bVisible\b", f.Text); // no dialog shown inline
        });
        Assert.Equal(["AppDialogProvider.razor"], sources.Where(f => f.Text.Contains("<MudDialogProvider", StringComparison.Ordinal)).Select(f => f.Name));
    }

    [Fact]
    public void The_loading_screen_while_signing_in_turns_its_ring_round_the_icon_and_says_it_is_loading()
    {
        var screen = Render<StartLoading>().Find(".start-loading"); // #127: AuthGate shows it

        Assert.Equal(("start-loading turning", "status"), (screen.ClassName, screen.GetAttribute("role")));
        Assert.Equal("Cargando", screen.QuerySelector(".start-loading-text")!.TextContent);
        Assert.Equal(("_content/Teddy.Ui/teddy-256.png", ""), (screen.QuerySelector("img")!.GetAttribute("src"), screen.QuerySelector("img")!.GetAttribute("alt"))); // the icon says nothing more
        Assert.Equal("true", screen.QuerySelector("svg.start-loading-ring")!.GetAttribute("aria-hidden"));
    }

    [Theory]
    [InlineData("Web", "start-loading")] // the ring fills as the app downloads
    [InlineData("Android", "start-loading turning")] // after the splash, the ring turns
    public void A_page_shows_the_loading_screen_until_the_app_starts(string app, string classes)
    {
        // #127: the same screen AuthGate's StartLoading shows while signing in, so one goes on from the other.
        var page = new AngleSharp.Html.Parser.HtmlParser().ParseDocument(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, app, "index.html")));

        var screen = page.QuerySelector("#app > .start-loading");

        Assert.NotNull(screen);
        Assert.Equal((classes, "status"), (screen.ClassName, screen.GetAttribute("role")));
        screen.InnerHtml.MarkupMatches(Render<StartLoading>().Find(".start-loading").InnerHtml); // the same icon, ring and words
    }

    [Fact]
    public void The_error_bar_keeps_what_blazor_looks_for_and_says_what_it_offers_the_same_in_both_apps()
    {
        // Blazor shows #blazor-error-ui and makes its .reload reload and its .dismiss close it (#127: a real button).
        var bar = Page("Web").QuerySelector("#blazor-error-ui")!;

        Assert.Equal("alert", bar.GetAttribute("role"));
        Assert.Equal("Ocurrió un error inesperado.", bar.QuerySelector(".error-bar-text span")!.TextContent);
        var reload = bar.QuerySelector("a.reload")!;
        Assert.Equal((".", "Volver a cargar"), (reload.GetAttribute("href"), reload.TextContent));
        var close = bar.QuerySelector("button.dismiss")!;
        Assert.Equal(("button", "Cerrar"), (close.GetAttribute("type"), close.GetAttribute("aria-label")));
        Assert.Equal(["true", "true"], bar.QuerySelectorAll(".error-bar-icon, .dismiss svg").Select(icon => icon.GetAttribute("aria-hidden")));
        Page("Android").QuerySelector("#blazor-error-ui")!.OuterHtml.MarkupMatches(bar.OuterHtml); // the Android app's page has the same
    }

    [Fact]
    public void The_web_app_s_new_version_bar_waits_hidden_with_the_one_button_its_script_takes()
    {
        // register-service-worker.js shows it and gives its button to the waiting version (D28; #127 its look).
        var bar = Page("Web").QuerySelector("#update-bar")!;

        Assert.Equal(("status", true), (bar.GetAttribute("role"), bar.HasAttribute("hidden")));
        Assert.Equal("Hay una versión nueva.", bar.QuerySelector(".update-bar-text")!.TextContent);
        Assert.Equal(["Actualizar"], bar.QuerySelectorAll("button").Select(b => b.TextContent));
        Assert.Equal("true", bar.QuerySelector(".update-bar-icon")!.GetAttribute("aria-hidden"));
    }

    private static AngleSharp.Html.Dom.IHtmlDocument Page(string app) =>
        new AngleSharp.Html.Parser.HtmlParser().ParseDocument(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, app, "index.html")));

    [Fact]
    public void The_android_app_shows_the_apps_name()
    {
        var page = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Android", "index.html"));
        var project = System.Xml.Linq.XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Android", "Teddy.Mobile.csproj"));

        Assert.Contains($"<title>{AppName.Value}</title>", page, StringComparison.Ordinal);
        Assert.Equal(AppName.Value, project.Descendants("ApplicationTitle").Single(e => e.Parent!.Attribute("Condition") is null).Value); // under the icon (a debug build: «Teddy dev»)
    }
}
