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
    [InlineData("Fondora\u200E")]  // a direction mark
    [InlineData("\u202EarodnoF")]  // shows reversed
    [InlineData("Ban\u2066co\u2069")]
    [InlineData("Ban\u200Cco")]   // a zero-width non-joiner
    [InlineData("Ban\u200Dco")]   // a zero-width joiner outside an emoji
    [InlineData("\u200DBanco")]
    public void A_name_with_a_control_character_is_refused(string typed) =>
        Assert.Equal("name", Assert.Throws<InvalidValueException>(() => Names.Valid(typed, "name", "category name")).Field);

    [Theory]
    [InlineData("Perro 🐕‍🦺")]
    [InlineData("Familia ❤️‍🔥")] // a joiner after an emoji-style selector
    public void An_emoji_sequence_is_a_fine_name(string typed) => Assert.Equal(typed, Names.Valid(typed, "name", "rubro name"));

    [Theory]
    [InlineData("Banco\u00A0X", "Banco X")]       // a non-breaking space, pasted from a web page
    [InlineData("\u2007Banco\u202FX\u3000", "Banco X")] // other spaces, around it too
    public void Any_other_space_becomes_a_plain_one(string typed, string kept) =>
        Assert.Equal(kept, Names.Valid(typed, "name", "name for an institution"));

    [Fact]
    public void An_accent_written_as_a_separate_mark_is_kept_as_typed() =>
        Assert.Equal("A\u0301vila", Names.Valid("A\u0301vila", "name", "name for an institution"));
}
