using MudBlazor;

namespace Teddy.Ui.Shell;

/// <summary>
/// The app's look: MudBlazor's theme in the redesign's palette (#91), light or dark as the device is set or as chosen on it (#212, ShownTheme),
/// with Inter for text and Space Grotesk for headings and money. Both fonts come with the app (wwwroot/fonts, D28), so
/// nothing is downloaded from another site (the browser security policy allows this origin only). What a theme can't say
/// (the fonts' files, the design's tokens for the screens, focus and scrollbars, the purples for text) is in
/// wwwroot/budget.css, whose tokens read these colours from MudBlazor's variables (ThemeTokensTests). Tertiary
/// isn't set: no screen uses it.
/// </summary>
internal static class BudgetTheme
{
    /// <summary>
    /// One theme's colours, named after budget.css's tokens, so one search finds a colour's uses: where one fills two of
    /// MudBlazor's slots, changing it changes both. budget.css repeats Page, Raised, Track, Text, TextMuted, Primary and
    /// Error (the page shows them before the app starts, when MudBlazor's variables don't exist yet; ThemeTokensTests
    /// checks them), and index.html's theme-color repeats Page. manifest.webmanifest and the Android app (App.cs's page,
    /// the splash screen's Color in its csproj, and Platforms/Android/Resources/values/colors.xml) repeat the dark Page.
    /// </summary>
    private sealed record Colors
    {
        public required string Page { get; init; }

        public required string Surface { get; init; }

        public required string Nav { get; init; } // --bg-nav

        public required string NavHover { get; init; } // --bg-nav-hover

        public required string Raised { get; init; } // --bg-raised

        public required string Track { get; init; } // --bg-track

        public required string Border { get; init; } // --border

        public required string BorderInput { get; init; } // --border-input: 3:1 on cards and page, so an empty field shows

        public required string Divider { get; init; } // --divider

        public required string Text { get; init; } // --text

        public required string Text2 { get; init; } // --text-2

        public required string Text3 { get; init; } // --text-3

        public required string TextMuted { get; init; } // --text-muted

        public required string TextFaint { get; init; } // --text-faint and --idle ("Sin gastos")

        public required string TextDisabled { get; init; } // --text-disabled

        public required string Brand { get; init; } // --brand: dark green in both, its text the dark theme's

        public required string Success { get; init; }

        public required string Warning { get; init; }

        public required string Error { get; init; } // --danger

        public required string OnStatus { get; init; } // text on a fill of the three above

        public required string Scrim { get; init; } // --scrim-dialog
    }

    private static readonly Colors Light = new()
    {
        Page = "#EFF5F0",
        Surface = "#FFFFFF",
        Nav = "#FFFFFF",
        NavHover = "#E6F0E8",
        Raised = "#E9F2EB",
        Track = "#DDE8DF",
        Border = "#D3E0D6",
        BorderInput = "#7C917F",
        Divider = "#E1EAE3",
        Text = "#14231A",
        Text2 = "#2E4335",
        Text3 = "#3E5446",
        TextMuted = "#53685A",
        TextFaint = "#5F7265",
        TextDisabled = "#9DABA1",
        Brand = "#14532D",
        Success = "#176C2D",
        Warning = "#805300",
        Error = "#B02E24",
        OnStatus = "#FFFFFF",
        Scrim = "#14231A73",
    };

    private static readonly Colors Dark = new()
    {
        Page = "#07120A",
        Surface = "#0F1F13",
        Nav = "#0A170D",
        NavHover = "#132617",
        Raised = "#142917",
        Track = "#1C331F",
        Border = "#1F3A24",
        BorderInput = "#4A7351", // lighter than the design's #2A4A30
        Divider = "#1B2E1F",
        Text = "#E8F0EB",
        Text2 = "#C6D4C8",
        Text3 = "#A5B8A7",
        TextMuted = "#95A897",
        TextFaint = "#819683",
        TextDisabled = "#4E6553",
        Brand = "#104416",
        Success = "#5BD46A",
        Warning = "#F5C451",
        Error = "#FF8B7B",
        OnStatus = "#07120A",
        Scrim = "#040A06EB",
    };

    // The purple of buttons and the selected option in both themes, always with white text on it. As text it is too dark
    // on the dark surfaces, so budget.css gives text and borders their own purples.
    private const string Primary = "#7346E0";

    private static readonly string[] Body = ["Inter", "system-ui", "sans-serif"];

    private static readonly string[] Display = ["Space Grotesk", "Inter", "system-ui", "sans-serif"];

    internal static MudTheme Theme { get; } = new()
    {
        PaletteLight = Fill(new PaletteLight(), Light),
        PaletteDark = Fill(new PaletteDark(), Dark),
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

    private static T Fill<T>(T palette, Colors colors)
        where T : Palette
    {
        palette.Primary = Primary;
        palette.PrimaryContrastText = "#FFFFFF";
        palette.Secondary = colors.Brand;
        palette.SecondaryContrastText = Dark.Text;
        palette.Info = Primary; // a notice («Sin conexión: se guardó…»)
        palette.InfoContrastText = "#FFFFFF";
        palette.Success = colors.Success;
        palette.SuccessContrastText = colors.OnStatus;
        palette.Warning = colors.Warning;
        palette.WarningContrastText = colors.OnStatus;
        palette.Error = colors.Error;
        palette.ErrorContrastText = colors.OnStatus;
        palette.Dark = colors.Nav;
        palette.DarkContrastText = colors.Text;
        palette.Black = Dark.Page;
        palette.White = "#FFFFFF";
        palette.Background = colors.Page;
        palette.BackgroundGray = colors.Raised;
        palette.Surface = colors.Surface;
        palette.DrawerBackground = colors.Nav;
        palette.DrawerText = colors.Text3;
        palette.DrawerIcon = colors.Text3;
        palette.AppbarBackground = colors.Nav;
        palette.AppbarText = colors.Text;
        palette.TextPrimary = colors.Text;
        palette.TextSecondary = colors.TextMuted;
        palette.TextDisabled = colors.TextFaint;
        palette.ActionDefault = colors.Text2;
        palette.ActionDisabled = colors.TextDisabled;
        palette.ActionDisabledBackground = colors.Track;
        palette.LinesDefault = colors.Border;
        palette.LinesInputs = colors.BorderInput;
        palette.TableLines = colors.Divider;
        palette.TableStriped = colors.Nav;
        palette.TableHover = colors.NavHover;
        palette.Divider = colors.Divider;
        palette.DividerLight = colors.Divider;
        palette.Skeleton = colors.Track;
        palette.OverlayDark = colors.Scrim;
        return palette;
    }
}
