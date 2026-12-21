using MudBlazor;

namespace BudgetManager.Ui.Shell;

/// <summary>
/// The app's look: MudBlazor's theme in the redesign's dark palette (#91), with Inter for text and Space Grotesk for
/// headings and money. Both fonts come with the app (wwwroot/fonts, D28), so nothing is downloaded from another site
/// (the browser security policy allows this origin only). What a theme can't say (the fonts' files, the design's
/// tokens for the screens, focus and scrollbars, the lighter purples for text) is in wwwroot/budget.css, which
/// repeats these colours.
/// </summary>
internal static class BudgetTheme
{
    /// <summary>
    /// The page's colour. The browser shows it before the app loads, so the web app's static files repeat it:
    /// index.html (theme-color), manifest.webmanifest (theme_color, background_color) and css/app.css.
    /// </summary>
    internal const string Page = "#07120A";

    /// <summary>
    /// The purple of buttons and the selected option, always with white text on it. As text on the dark surfaces it
    /// is too dark to read, so budget.css gives text and borders lighter purples. css/app.css repeats it.
    /// </summary>
    internal const string Primary = "#7346E0";

    private static readonly string[] Body = ["Inter", "system-ui", "sans-serif"];

    private static readonly string[] Display = ["Space Grotesk", "Inter", "system-ui", "sans-serif"];

    internal static MudTheme Theme { get; } = new()
    {
        PaletteDark = new PaletteDark
        {
            Primary = Primary,
            PrimaryContrastText = "#FFFFFF",
            Secondary = "#104416",
            SecondaryContrastText = "#E8F0EB",
            Tertiary = "#C4B0FF",
            TertiaryContrastText = Page,
            Info = "#B69CFF",
            InfoContrastText = Page,
            Success = "#5BD46A",
            SuccessContrastText = Page,
            Warning = "#F5C451",
            WarningContrastText = Page,
            Error = "#FF8B7B",
            ErrorContrastText = Page,
            Dark = "#0A170D",
            DarkContrastText = "#E8F0EB",
            Black = Page,
            White = "#FFFFFF",
            Background = Page,
            BackgroundGray = "#142917",
            Surface = "#0F1F13",
            DrawerBackground = "#0A170D",
            DrawerText = "#A5B8A7",
            DrawerIcon = "#A5B8A7",
            AppbarBackground = "#0A170D",
            AppbarText = "#E8F0EB",
            TextPrimary = "#E8F0EB",
            TextSecondary = "#95A897",
            TextDisabled = "#819683",
            ActionDefault = "#C6D4C8",
            ActionDisabled = "#4E6553",
            ActionDisabledBackground = "#1C331F",
            LinesDefault = "#1F3A24",
            LinesInputs = "#2A4A30",
            TableLines = "#1B2E1F",
            TableStriped = "#0A170D",
            TableHover = "#132617",
            Divider = "#1B2E1F",
            DividerLight = "#1B2E1F",
            Skeleton = "#1C331F",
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
            // Page titles (32 on wide screens; budget.css makes them 24 on a phone).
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
