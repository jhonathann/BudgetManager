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
/// The file holds the text in that plain form: a bank's parser (#112) reads notifications through the same step.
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

    /// <summary>One notification as a line of the file (its app, title and text masked), for <see cref="MaskedSamples.Of"/>.</summary>
    internal static string Line(string label, string package, CapturedNotification notification, IReadOnlySet<string> names) =>
        JsonSerializer.Serialize(new Sample(label, package, Mask(notification.Title, names), Mask(notification.Text, names)), Lines);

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
/// One app's samples, masked (<see cref="Of"/>, the only way to make them): the file's name, the app, how many
/// notifications, and its text. The only thing the phone saves to its Downloads (<see cref="ICaptureDevice.SaveSamplesAsync"/>).
/// </summary>
public sealed class MaskedSamples
{
    /// <summary>How every export's name starts (the phone deletes its own by it).</summary>
    public const string FilePrefix = "teddy-muestras-";

    private MaskedSamples(string fileName, string package, int count, string content) =>
        (FileName, Package, Count, Content) = (fileName, package, count, content);

    /// <summary>The file's name: the app and when it was made («teddy-muestras-com.example.bank-20261227-093015.jsonl»).</summary>
    public string FileName { get; }

    /// <summary>The app whose notifications these are.</summary>
    public string Package { get; }

    public int Count { get; }

    public string Content { get; }

    /// <summary>
    /// One app's notifications kept, masked (<see cref="CaptureSamples"/>, the signed-in member's <paramref name="name"/>
    /// hidden), one per line, oldest first, named for <paramref name="madeAt"/> (the phone's time, always in the Gregorian
    /// calendar).
    /// </summary>
    public static MaskedSamples Of(string label, string package, IEnumerable<CapturedNotification> kept, string? name, DateTimeOffset madeAt)
    {
        ArgumentNullException.ThrowIfNull(kept);
        var names = CaptureSamples.Words(name);
        var lines = kept.OrderBy(n => n.PostedAt).Select(n => CaptureSamples.Line(label, package, n, names) + "\n").ToList();
        return new(string.Create(CultureInfo.InvariantCulture, $"{FilePrefix}{package}-{madeAt:yyyyMMdd-HHmmss}.jsonl"), package, lines.Count, string.Concat(lines));
    }
}
