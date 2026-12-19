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
    public void A_name_with_a_control_character_is_refused(string typed) =>
        Assert.Equal("name", Assert.Throws<InvalidValueException>(() => Names.Valid(typed, "name", "category name")).Field);

    [Fact]
    public void An_emoji_sequence_is_a_fine_name() => Assert.Equal("Perro 🐕‍🦺", Names.Valid("Perro 🐕‍🦺", "name", "rubro name"));
}
