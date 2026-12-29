using BudgetManager.Domain.Refusals;

namespace BudgetManager.Domain.Tests.Refusals;

public class NamesTests
{
    [Theory]
    [InlineData("Luis", "Luis")]
    [InlineData("  Comida  ", "Comida")]
    [InlineData("a", "a")]
    public void A_name_is_kept_without_surrounding_spaces(string typed, string kept) =>
        Assert.Equal(kept, Names.Valid(typed, "name", "category name"));

    [Fact]
    public void A_name_may_have_exactly_the_maximum_length() =>
        Assert.Equal(Names.MaxLength, Names.Valid(new string('a', Names.MaxLength), "name", "category name").Length);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void An_empty_name_is_refused_naming_its_field(string? typed)
    {
        var refusal = Assert.Throws<InvalidValueException>(() => Names.Valid(typed, "displayName", "member name"));

        Assert.Equal(("displayName", "A member name needs 1 to 100 characters, none of them hidden (control or zero-width characters)."), (refusal.Field, refusal.Message));
    }

    [Fact]
    public void A_name_one_past_the_maximum_is_refused() =>
        Assert.Throws<InvalidValueException>(() => Names.Valid(new string('a', Names.MaxLength + 1), "name", "category name"));

    [Fact]
    public void Every_refusal_kind_is_a_refusal_with_its_message()
    {
        RefusalException[] refusals = [new NotFoundException("No such member."), new ConflictException("Taken."), new InvalidValueException("name", "Bad.")];

        Assert.Equal(["No such member.", "Taken.", "Bad."], refusals.Select(r => r.Message));
    }

    [Theory]
    [InlineData("Ana\u0000")]
    [InlineData("Ana\nLuis")]
    [InlineData("Co\u0007mida")]
    [InlineData("Mercado\u200B")]   // looks the same as "Mercado"
    [InlineData("Mer\u2060cado")]
    [InlineData("\uFEFFMercado")]
    [InlineData("Merca\u00ADdo")]
    [InlineData("Fondora\u200E")]  // direction marks
    [InlineData("Fondora\u200F")]
    [InlineData("Fondora\u061C")]
    [InlineData("\u202EarodnoF")]  // shows reversed
    [InlineData("\u202AFondora\u202C")]
    [InlineData("\u202BFondora")]
    [InlineData("\u202DFondora")]
    [InlineData("Ban\u2066co\u2069")]
    [InlineData("Ban\u2067co")]
    [InlineData("Ban\u2068co")]
    [InlineData("Ban\u200Cco")]   // a zero-width non-joiner
    [InlineData("Ban\u200Dco")]   // a zero-width joiner outside an emoji
    [InlineData("\u200DBanco")]
    [InlineData("Ahorro 🐷\u200D")]  // after an emoji, but not between two
    [InlineData("Ahorro 🐷\u200D x")]
    [InlineData("Ahorro\u200D🐷")]   // before an emoji, after a letter
    [InlineData("Fondora\uFE0F\u200D")] // a style selector with no emoji
    [InlineData("Fondora\uFE0F")]
    [InlineData("Fondora\uFE00")]  // the first selector
    [InlineData("\uFE0FFondora")]  // a selector before anything
    [InlineData("Fondora\U0001D400\u200D")] // a character outside the BMP that isn't an emoji
    [InlineData("Fondora\u2063")]  // an invisible operator
    [InlineData("Fondora\u206A")]
    [InlineData("Fondora\u180E")]
    [InlineData("Fondora\uFFF9")]
    [InlineData("\u0600Fondora")]
    [InlineData("Fondora\U000E0041")] // a tag
    [InlineData("Fondora\U0001D173")]
    [InlineData("Fondora\u034F")]  // blanks
    [InlineData("\u3164")]         // a name that looks blank
    [InlineData("\u115F\u1160")]
    [InlineData("Fondora\uFFA0")]
    [InlineData("Fondora\u2800")]
    [InlineData("Fondora\u17B4")]
    [InlineData("Fondora\u00AD")]  // Unicode's ignorable characters, at the ends of its ranges
    [InlineData("Fondora\U000E0100")]
    [InlineData("\U000E0100")]
    [InlineData("Fondora\u180B")]
    [InlineData("Fondora\u180F")]
    [InlineData("Fondora\u2065")]
    [InlineData("Fondora\uFFF0")]
    [InlineData("Fondora\uFFF8")]
    [InlineData("Fondora\U0001BCA0")]
    [InlineData("Fondora\U0001BCA3")]
    [InlineData("Fondora\U0001D17A")]
    [InlineData("Fondora\U000E0FFF")]
    [InlineData("🐷\uFE0E")]       // the text-style selector
    [InlineData("Portafolio 1\uFE0F")]  // after a digit, but no keycap
    [InlineData("Portafolio 1\uFE0F x")]
    [InlineData("Fondora\uFE0F\u20E3")] // a keycap needs a digit, '#' or '*'
    [InlineData("Plan A\uFE0F\u20E3")]
    [InlineData("Fondora °\uFE0F")]     // after a plain symbol
    [InlineData("©\u200D©")]
    public void A_name_with_a_control_character_is_refused(string typed) =>
        Assert.Equal("name", Assert.Throws<InvalidValueException>(() => Names.Valid(typed, "name", "category name")).Field);

    [Theory]
    [InlineData("Perro 🐕‍🦺")]
    [InlineData("Familia ❤️‍🔥")]   // a joiner after an emoji's style selector
    [InlineData("Médica 🧑‍⚕️")]     // an emoji and a symbol, with its selector
    [InlineData("Trabajo 👩🏽‍💻")]  // a joiner after a skin tone
    [InlineData("Bien 👍🏽")]
    [InlineData("Día 1️⃣")]          // keycaps
    [InlineData("0️⃣ 9️⃣ #️⃣ *️⃣")]
    [InlineData("🐕‍🦺 Perro")]       // an emoji first
    [InlineData("❤️‍🔥 Familia")]     // its style selector second
    [InlineData("👩🏻‍💻 👩🏿‍💻")]     // the lightest and darkest skin tones
    [InlineData("Paz 🏳️‍🌈")]
    [InlineData("Arriba ↕️")]        // the first symbol taken for an emoji
    [InlineData("❤️ © 2026 ®")]      // plain symbols, no selector
    public void An_emoji_sequence_is_a_fine_name(string typed) => Assert.Equal(typed, Names.Valid(typed, "name", "rubro name"));

    [Theory]
    [InlineData("Banco\u00A0X", "Banco X")]       // a non-breaking space, pasted from a web page
    [InlineData("\u2007Banco\u202FX\u3000", "Banco X")] // other spaces, around it too
    [InlineData("Fondora\u00A0 Capital", "Fondora Capital")] // a run of spaces becomes one
    [InlineData("Mi   casa", "Mi casa")]
    public void Any_other_space_becomes_a_plain_one_and_a_run_of_them_one(string typed, string kept) =>
        Assert.Equal(kept, Names.Valid(typed, "name", "name for an institution"));

    [Theory]
    [InlineData("A\u0301vila", "Ávila")]
    [InlineData("Pen\u0303a", "Peña")]
    [InlineData("PEN\u0303A", "PEÑA")]
    [InlineData("Gu\u0308ell", "Güell")]
    [InlineData("U\u0308 a\u0301 e\u0301 i\u0301 o\u0301 u\u0301 E\u0301 I\u0301 O\u0301 U\u0301", "Ü á é í ó ú É Í Ó Ú")]
    [InlineData("e\u0300", "e\u0300")] // not a Spanish letter: kept as typed
    [InlineData("\u0301a", "\u0301a")] // an accent with no letter before it
    public void A_spanish_letter_written_with_a_separate_accent_becomes_the_one_letter(string typed, string kept) =>
        Assert.Equal(kept, Names.Valid(typed, "name", "name for an institution"));
}
