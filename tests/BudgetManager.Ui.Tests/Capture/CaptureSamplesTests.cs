using System.Globalization;
using BudgetManager.Ui.Capture;

namespace BudgetManager.Ui.Tests.Capture;

/// <summary>The masked samples (D7, #111 part 2): numbers as #, the member's name hidden, every other word kept. Made up (D12).</summary>
public class CaptureSamplesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 27, 9, 30, 15, TimeSpan.Zero);
    private static readonly IReadOnlySet<string> Ana = CaptureSamples.Words("Ana María de la Peña");

    [Theory]
    [InlineData("Compra por $1.234.567,89 en ÉXITO con tarjeta **4321 el 26/12 a las 14:05", "Compra por $#.###.###,## en ÉXITO con tarjeta **#### el ##/## a las ##:##")]
    [InlineData("Hola ANA, tu código es 123456", "Hola [nombre], tu código es ######")]
    [InlineData("Transferencia de maria pena", "Transferencia de [nombre] [nombre]")] // any case, without the accents
    [InlineData("Hola Pen\u0303a", "Hola [nombre]")] // an accent written apart
    [InlineData("Hola Ａｎａ y A\u200BNA", "Hola [nombre] y [nombre]")] // fullwidth, and split by an invisible character
    [InlineData("Saldo ² ① 𝟏𝟐 ½ ١٢ １２ Ⅻ", "Saldo # # ## # ## ## #")] // every kind of number
    [InlineData("Anabel compró en La Ganga", "Anabel compró en La Ganga")] // whole words only, and «de», «la» are no name
    public void Numbers_and_the_members_name_are_masked_the_rest_stays(string text, string masked) =>
        Assert.Equal(masked, CaptureSamples.Mask(text, Ana));

    [Fact]
    public void A_name_written_apart_or_fullwidth_is_hidden_too()
    {
        Assert.Equal("Hola [nombre]", CaptureSamples.Mask("Hola JOSE", CaptureSamples.Words("Jose\u0301")));
        Assert.Equal("Hola [nombre]", CaptureSamples.Mask("Hola Ana", CaptureSamples.Words("Ａｎａ")));
    }

    [Fact]
    public void Nothing_to_mask_stays_nothing()
    {
        Assert.Null(CaptureSamples.Mask(null, Ana));
        Assert.Empty(CaptureSamples.Words(null));
        Assert.Equal("Hola Ana", CaptureSamples.Mask("Hola Ana", CaptureSamples.Words(null)));
        Assert.Throws<ArgumentNullException>(() => CaptureSamples.Mask("x", null!));
        Assert.Throws<ArgumentNullException>(() => MaskedSamples.Of("Banco", "com.example.bank", null!, null, Now));
    }

    [Fact]
    public void The_file_has_one_masked_notification_a_line_oldest_first_without_when()
    {
        CapturedNotification[] kept =
        [
            new(Guid.CreateVersion7(), "com.example.bank", "k1", Now.AddHours(1), "Compra aprobada", "Pagaste $12.000 en Panadería"),
            new(Guid.CreateVersion7(), "com.example.bank", null, Now, null, "Hola Ana"),
        ];

        var samples = MaskedSamples.Of("Banco Ñandú", "com.example.bank", kept, "Ana", Now);

        Assert.Equal(("teddy-muestras-com.example.bank-20261227-093015.jsonl", "com.example.bank", 2), (samples.FileName, samples.Package, samples.Count));
        Assert.Equal(
            """
            {"app":"Banco Ñandú","package":"com.example.bank","title":null,"text":"Hola [nombre]"}
            {"app":"Banco Ñandú","package":"com.example.bank","title":"Compra aprobada","text":"Pagaste $##.### en Panadería"}

            """.ReplaceLineEndings("\n"),
            samples.Content);
    }

    [Fact]
    public void The_files_name_is_in_the_gregorian_calendar_whatever_the_phones_language()
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("th-TH"); // a Buddhist calendar
            Assert.Equal("teddy-muestras-x-20261227-093015.jsonl", MaskedSamples.Of("X", "x", [], null, Now).FileName);
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }
}
