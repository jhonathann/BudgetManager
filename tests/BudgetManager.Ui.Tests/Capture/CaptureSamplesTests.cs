using BudgetManager.Ui.Capture;

namespace BudgetManager.Ui.Tests.Capture;

/// <summary>The masked samples (D7, #111 part 2): digits as #, the member's name hidden, every other word kept. Made up (D12).</summary>
public class CaptureSamplesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 27, 15, 0, 0, TimeSpan.Zero);
    private static readonly IReadOnlySet<string> Ana = CaptureSamples.Words("Ana María de la Peña");

    [Theory]
    [InlineData("Compra por $1.234.567,89 en ÉXITO con tarjeta **4321 el 26/12 a las 14:05", "Compra por $#.###.###,## en ÉXITO con tarjeta **#### el ##/## a las ##:##")]
    [InlineData("Hola ANA, tu código es 123456", "Hola [nombre], tu código es ######")]
    [InlineData("Transferencia de maria pena", "Transferencia de [nombre] [nombre]")] // any case, without the accents
    [InlineData("Anabel compró en La Ganga", "Anabel compró en La Ganga")] // whole words only, and «de», «la» are no name
    public void Digits_and_the_members_name_are_masked_the_rest_stays(string text, string masked) =>
        Assert.Equal(masked, CaptureSamples.Mask(text, Ana));

    [Fact]
    public void Nothing_to_mask_stays_nothing()
    {
        Assert.Null(CaptureSamples.Mask(null, Ana));
        Assert.Empty(CaptureSamples.Words(null));
        Assert.Equal("Hola Ana", CaptureSamples.Mask("Hola Ana", CaptureSamples.Words(null)));
        Assert.Throws<ArgumentNullException>(() => CaptureSamples.Mask("x", null!));
        Assert.Throws<ArgumentNullException>(() => CaptureSamples.File(null!, null));
    }

    [Fact]
    public void The_file_has_one_masked_notification_a_line_oldest_first_without_when()
    {
        (string, CapturedNotification)[] kept =
        [
            ("Banco Ñandú", new(Guid.CreateVersion7(), "com.example.bank", "k1", Now.AddHours(1), "Compra aprobada", "Pagaste $12.000 en Panadería")),
            ("Banco Ñandú", new(Guid.CreateVersion7(), "com.example.bank", null, Now, null, "Hola Ana")),
        ];

        Assert.Equal(
            """
            {"app":"Banco Ñandú","package":"com.example.bank","title":null,"text":"Hola [nombre]"}
            {"app":"Banco Ñandú","package":"com.example.bank","title":"Compra aprobada","text":"Pagaste $##.### en Panadería"}

            """.ReplaceLineEndings("\n"),
            CaptureSamples.File(kept, "Ana"));
    }
}
