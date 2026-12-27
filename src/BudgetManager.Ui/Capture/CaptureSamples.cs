using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Text.Unicode;

namespace BudgetManager.Ui.Capture;

/// <summary>
/// The samples for building a bank's parser (D7, #111 part 2): one app's notifications kept, masked, one per line as
/// JSON (the app's name and package, the title and the text, in the order they came, without when). Masked: the text is
/// read in its plain form (fullwidth forms as plain ones, invisible characters gone: «Ａｎａ» is «Ana»), then every
/// number character is «#» (any kind: «²», «①», «𝟏») (amounts, card and account numbers, dates, codes: their dots, commas and signs stay, so a
/// parser sees the format), and the signed-in member's name, word by word (three letters or more), «[nombre]»; every
/// other word stays (other people's names too). Only this masked file leaves the phone (<see cref="MaskedSamples"/>).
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

    /// <summary>
    /// The file: one masked notification per line, oldest first, named for when it was made («teddy-muestras-20261227-093015.jsonl», in
    /// the phone's time, always in the Gregorian calendar).
    /// </summary>
    public static MaskedSamples File(IEnumerable<(string Label, CapturedNotification Notification)> kept, string? name, DateTimeOffset madeAt)
    {
        ArgumentNullException.ThrowIfNull(kept);
        var names = Words(name);
        var file = new StringBuilder();
        var count = 0;
        foreach (var (label, notification) in kept.OrderBy(k => k.Notification.PostedAt))
        {
            file.Append(JsonSerializer.Serialize(new Sample(label, notification.App, Mask(notification.Title, names), Mask(notification.Text, names)), Lines)).Append('\n');
            count++;
        }

        return new(string.Create(CultureInfo.InvariantCulture, $"teddy-muestras-{madeAt:yyyyMMdd-HHmmss}.jsonl"), count, file.ToString());
    }

    /// <summary>A text masked: read plain, its number characters as «#», the name's words (any case or accent) as «[nombre]».</summary>
    public static string? Mask(string? text, IReadOnlySet<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        if (text is null)
        {
            return null;
        }

        var named = Word().Replace(Plain(text), word => names.Contains(Key(word.Value)) ? Name : word.Value);
        var masked = new StringBuilder(named.Length);
        foreach (var rune in named.EnumerateRunes())
        {
            masked.Append(Rune.GetUnicodeCategory(rune) is UnicodeCategory.DecimalDigitNumber or UnicodeCategory.LetterNumber or UnicodeCategory.OtherNumber
                ? "#"
                : rune.ToString());
        }

        return masked.ToString();
    }

    /// <summary>The words of a name a sample hides: three letters or more (not «de», «la»), as compared (no case, no accents).</summary>
    public static IReadOnlySet<string> Words(string? name) =>
        name is null ? new HashSet<string>() : Word().Matches(Plain(name)).Select(w => Key(w.Value)).Where(w => w.Length >= 3).ToHashSet();

    // A text in its plain form: fullwidth letters and digits as plain ones («Ａｎａ» is «Ana»), invisible characters gone
    // (a zero-width space can't split a name). Other number forms are masked as they are (Mask).
    private static string Plain(string text) =>
        new([.. text.Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.Format).Select(c => c is >= '\uFF01' and <= '\uFF5E' ? (char)(c - 0xFEE0) : c)]);

    // A word as compared: upper case, without its accents («José» and «JOSE» are one).
    private static string Key(string word) =>
        new([.. word.Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            .Select(c => char.ToUpperInvariant(c))]);

    [GeneratedRegex(@"\p{L}[\p{L}\p{Mn}]*")]
    private static partial Regex Word();

    private sealed record Sample(string App, string Package, string? Title, string? Text);
}

/// <summary>
/// One app's samples, masked (<see cref="CaptureSamples.File"/>, the only maker): the file's name, how many notifications,
/// and its text. The only thing the phone saves to its Downloads (<see cref="ICaptureDevice.SaveSamplesAsync"/>).
/// </summary>
public sealed class MaskedSamples
{
    internal MaskedSamples(string fileName, int count, string content) => (FileName, Count, Content) = (fileName, count, content);

    public string FileName { get; }

    public int Count { get; }

    public string Content { get; }
}
