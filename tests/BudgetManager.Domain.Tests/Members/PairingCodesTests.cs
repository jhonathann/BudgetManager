using BudgetManager.Domain.Members;

namespace BudgetManager.Domain.Tests.Members;

public class PairingCodesTests
{
    [Fact]
    public void Generated_codes_have_8_characters_from_the_alphabet()
    {
        for (var i = 0; i < 100; i++)
        {
            var code = PairingCodes.Generate();

            Assert.Equal(8, code.Length);
            Assert.All(code, c => Assert.Contains(c, PairingCodes.Alphabet));
        }
    }

    [Fact]
    public void Generated_codes_are_random()
    {
        var codes = Enumerable.Range(0, 1000).Select(_ => PairingCodes.Generate()).ToHashSet();

        Assert.Equal(1000, codes.Count);
    }

    [Fact]
    public void Generated_codes_use_the_whole_alphabet()
    {
        var used = Enumerable.Range(0, 2000).SelectMany(_ => PairingCodes.Generate()).ToHashSet();

        Assert.Equal(PairingCodes.Alphabet.Length, used.Count);
    }

    [Fact]
    public void The_alphabet_has_no_look_alike_letters() =>
        Assert.DoesNotContain(PairingCodes.Alphabet, c => c is 'I' or 'L' or 'O' or 'U');

    [Fact]
    public void Codes_are_shown_with_a_hyphen_in_the_middle() =>
        Assert.Equal("K7QM-2XPF", PairingCodes.Format("K7QM2XPF"));

    [Theory]
    [InlineData("K7QM2XP")]
    [InlineData("K7QM2XPFF")]
    public void Only_full_codes_can_be_formatted(string code) =>
        Assert.Throws<ArgumentException>(() => PairingCodes.Format(code));

    [Fact]
    public void Formatting_requires_a_code() =>
        Assert.Throws<ArgumentNullException>(() => PairingCodes.Format(null!));

    [Theory]
    [InlineData("K7QM2XPF")]
    [InlineData("K7QM-2XPF")]
    [InlineData("k7qm-2xpf")]
    [InlineData(" K7QM 2XPF ")]
    public void Typed_codes_are_normalized(string typed) =>
        Assert.Equal("K7QM2XPF", PairingCodes.Normalize(typed));

    [Theory]
    [InlineData("O0OO-1111", "00001111")]
    [InlineData("iIlL-0000", "11110000")]
    public void Look_alike_letters_are_read_as_digits(string typed, string expected) =>
        Assert.Equal(expected, PairingCodes.Normalize(typed));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("K7QM-2XP")]       // too short
    [InlineData("K7QM-2XPFF")]     // too long
    [InlineData("K7QM-2XPU")]      // U is not in the alphabet
    [InlineData("K7QM_2XPF")]      // underscore is not a separator
    public void Invalid_input_is_rejected(string? typed) =>
        Assert.Null(PairingCodes.Normalize(typed));

    [Fact]
    public void Codes_live_ten_minutes() =>
        Assert.Equal(TimeSpan.FromMinutes(10), PairingCodes.Lifetime);
}
