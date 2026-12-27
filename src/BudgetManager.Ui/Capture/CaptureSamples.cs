using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Text.Unicode;

namespace BudgetManager.Ui.Capture;

/// <summary>
/// The samples for building the banks' parsers (D7, #111 part 2): the notifications kept, masked, one per line as JSON
/// (the app's name and package, the title and the text, in the order they came, without when). Masked: every digit is
/// «#» (amounts, card and account numbers, dates, codes: their dots, commas and signs stay, so a parser sees the
/// format), and the signed-in member's name, word by word, «[nombre]»; every other word stays. Only this masked text
/// leaves the phone.
/// </summary>
public static partial class CaptureSamples
{
    /// <summary>What a name in a sample reads as.</summary>
    public const string Name = "[nombre]";

    // Letters and their accents read as letters: «Á» stays «Á» in the file, not «\u00C1».
    private static readonly JsonSerializerOptions Lines = new()
    {
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    /// <summary>The file: one masked notification per line, oldest first.</summary>
    public static string File(IEnumerable<(string Label, CapturedNotification Notification)> kept, string? name)
    {
        ArgumentNullException.ThrowIfNull(kept);
        var names = Words(name);
        var file = new StringBuilder();
        foreach (var (label, notification) in kept.OrderBy(k => k.Notification.PostedAt))
        {
            file.Append(JsonSerializer.Serialize(new Sample(label, notification.App, Mask(notification.Title, names), Mask(notification.Text, names)), Lines)).Append('\n');
        }

        return file.ToString();
    }

    /// <summary>A text masked: digits as «#», the name's words (three letters or more, any case or accent) as «[nombre]».</summary>
    public static string? Mask(string? text, IReadOnlySet<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        if (text is null)
        {
            return null;
        }

        var named = Word().Replace(text, word => names.Contains(Plain(word.Value)) ? Name : word.Value);
        return Digit().Replace(named, "#");
    }

    /// <summary>The words of a name a sample hides: three letters or more (not «de», «la»), plain (no case, no accents).</summary>
    public static IReadOnlySet<string> Words(string? name) =>
        name is null ? new HashSet<string>() : Word().Matches(name).Select(w => Plain(w.Value)).Where(w => w.Length >= 3).ToHashSet();

    // A word as compared: upper case, without its accents («José» and «JOSE» are one).
    private static string Plain(string word) =>
        new([.. word.Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            .Select(c => char.ToUpperInvariant(c))]);

    [GeneratedRegex(@"\p{L}[\p{L}\p{Mn}]*")]
    private static partial Regex Word();

    [GeneratedRegex(@"\p{Nd}")]
    private static partial Regex Digit();

    private sealed record Sample(string App, string Package, string? Title, string? Text);
}
