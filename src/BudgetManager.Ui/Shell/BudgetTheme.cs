using MudBlazor;

namespace BudgetManager.Ui.Shell;

/// <summary>
/// The app's look: MudBlazor's theme in the redesign's dark palette (#91), with Inter for text and Space Grotesk for
/// headings and money. The app is dark only: there is no light palette (MudBlazor's own default would show), so the
/// theme provider is always in dark mode. Both fonts come with the app (wwwroot/fonts, D28), so nothing is downloaded
/// from another site (the browser security policy allows this origin only). What a theme can't say (the fonts' files,
/// the design's tokens for the screens, focus and scrollbars, the lighter purples for text) is in wwwroot/budget.css,
/// whose tokens read these colours from MudBlazor's variables (ThemeTokensTests). Tertiary and Info aren't set: no
/// screen uses them, and their purples are budget.css's own (--primary-text, --primary-focus).
/// </summary>
internal static class BudgetTheme
{
    // Named after budget.css's tokens, so one search finds a colour's uses: where one fills two of MudBlazor's slots,
    // changing it changes both. budget.css repeats Page, Raised, Track, Text, TextMuted, Primary and Error (the page
    // shows them before the app starts, when MudBlazor's variables don't exist yet; ThemeTokensTests checks them), and
    // index.html's theme-color and manifest.webmanifest repeat Page, as the Android app does (App.cs's page, the
    // splash screen's Color in its csproj, and Platforms/Android/Resources/values/colors.xml).
    private const string Page = "#07120A";
    private const string Nav = "#0A170D"; // --bg-nav
    private const string NavHover = "#132617"; // --bg-nav-hover
    private const string Raised = "#142917"; // --bg-raised
    private const string Track = "#1C331F"; // --bg-track
    private const string Divider = "#1B2E1F"; // --divider
    private const string Text = "#E8F0EB"; // --text
    private const string Text2 = "#C6D4C8"; // --text-2
    private const string Text3 = "#A5B8A7"; // --text-3
    private const string TextMuted = "#95A897"; // --text-muted
    private const string TextFaint = "#819683"; // --text-faint and --idle ("Sin gastos")
    private const string Error = "#FF8B7B"; // --danger

    // The purple of buttons and the selected option, always with white text on it. As text on the dark surfaces it is
    // too dark to read, so budget.css gives text and borders lighter purples.
    private const string Primary = "#7346E0";

    private static readonly string[] Body = ["Inter", "system-ui", "sans-serif"];

    private static readonly string[] Display = ["Space Grotesk", "Inter", "system-ui", "sans-serif"];

    internal static MudTheme Theme { get; } = new()
    {
        PaletteDark = new PaletteDark
        {
            Primary = Primary,
            PrimaryContrastText = "#FFFFFF",
            Secondary = "#104416",
            SecondaryContrastText = Text,
            Success = "#5BD46A",
            SuccessContrastText = Page,
            Warning = "#F5C451",
            WarningContrastText = Page,
            Error = Error,
            ErrorContrastText = Page,
            Dark = Nav,
            DarkContrastText = Text,
            Black = Page,
            White = "#FFFFFF",
            Background = Page,
            BackgroundGray = Raised,
            Surface = "#0F1F13",
            DrawerBackground = Nav,
            DrawerText = Text3,
            DrawerIcon = Text3,
            AppbarBackground = Nav,
            AppbarText = Text,
            TextPrimary = Text,
            TextSecondary = TextMuted,
            TextDisabled = TextFaint,
            ActionDefault = Text2,
            ActionDisabled = "#4E6553",
            ActionDisabledBackground = Track,
            LinesDefault = "#1F3A24",
            // A field's outline: lighter than the design's #2A4A30, so an empty field shows (3:1 on cards and page).
            LinesInputs = "#4A7351",
            TableLines = Divider,
            TableStriped = Nav,
            TableHover = NavHover,
            Divider = Divider,
            DividerLight = Divider,
            Skeleton = Track,
            OverlayDark = "#040A06EB",
        },
        LayoutProperties = new LayoutProperties
        {
            DefaultBorderRadius = "12px",
            DrawerWidthLeft = "232px",
        },
        Typography = new Typography
        {
            Default = new DefaultTypography
            {
                FontFamily = Body,
                FontSize = "0.875rem",
                FontWeight = "400",
                LineHeight = "1.5",
                LetterSpacing = "normal",
            },
            H1 = new H1Typography { FontFamily = Display, FontSize = "2.125rem", FontWeight = "600", LineHeight = "1.1", LetterSpacing = "-0.02em" },
            H2 = new H2Typography { FontFamily = Display, FontSize = "2rem", FontWeight = "600", LineHeight = "1.15", LetterSpacing = "-0.02em" },
            H3 = new H3Typography { FontFamily = Display, FontSize = "1.75rem", FontWeight = "600", LineHeight = "1.2", LetterSpacing = "-0.01em" },
            // Page titles (as the page's h1: 32 on wide screens, budget.css makes them 24 on a phone).
            H4 = new H4Typography { FontFamily = Display, FontSize = "2rem", FontWeight = "600", LineHeight = "1.2", LetterSpacing = "-0.02em" },
            H5 = new H5Typography { FontFamily = Display, FontSize = "1.375rem", FontWeight = "600", LineHeight = "1.3", LetterSpacing = "normal" },
            // Section and dialog titles.
            H6 = new H6Typography { FontFamily = Display, FontSize = "1.125rem", FontWeight = "600", LineHeight = "1.35", LetterSpacing = "normal" },
            // Card titles: a category's or a member's name.
            Subtitle1 = new Subtitle1Typography { FontFamily = Body, FontSize = "1rem", FontWeight = "600", LineHeight = "1.4", LetterSpacing = "normal" },
            Subtitle2 = new Subtitle2Typography { FontFamily = Body, FontSize = "0.875rem", FontWeight = "600", LineHeight = "1.4", LetterSpacing = "normal" },
            Body1 = new Body1Typography { FontFamily = Body, FontSize = "0.875rem", FontWeight = "400", LineHeight = "1.5", LetterSpacing = "normal" },
            // A row's second line, meta text.
            Body2 = new Body2Typography { FontFamily = Body, FontSize = "0.8125rem", FontWeight = "400", LineHeight = "1.45", LetterSpacing = "normal" },
            Caption = new CaptionTypography { FontFamily = Body, FontSize = "0.75rem", FontWeight = "400", LineHeight = "1.4", LetterSpacing = "normal" },
            // Buttons in sentence case, as the screens write them ("Agregar", not "AGREGAR").
            Button = new ButtonTypography { FontFamily = Body, FontSize = "0.875rem", FontWeight = "600", LineHeight = "1.5", LetterSpacing = "normal", TextTransform = "none" },
            // Eyebrow labels above a section.
            Overline = new OverlineTypography { FontFamily = Body, FontSize = "0.75rem", FontWeight = "600", LineHeight = "1.4", LetterSpacing = "0.06em", TextTransform = "uppercase" },
        },
    };
}
