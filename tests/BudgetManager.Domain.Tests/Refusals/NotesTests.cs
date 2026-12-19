using BudgetManager.Domain.Refusals;

namespace BudgetManager.Domain.Tests.Refusals;

public class NotesTests
{
    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData("  Prima de diciembre ", "Prima de diciembre")]
    public void A_note_is_kept_trimmed_and_an_empty_one_is_none(string? typed, string? kept) =>
        Assert.Equal(kept, Notes.Valid(typed, "description"));

    [Fact]
    public void A_note_may_have_exactly_the_maximum_length() =>
        Assert.Equal(Notes.MaxLength, Notes.Valid(new string('a', Notes.MaxLength), "description")!.Length);

    [Fact]
    public void A_longer_note_is_refused_naming_its_field()
    {
        var refusal = Assert.Throws<InvalidValueException>(() => Notes.Valid(new string('a', Notes.MaxLength + 1), "description"));

        Assert.Equal(("description", "A note has at most 200 characters, and no hidden characters (control or zero-width) other than line breaks and tabs."), (refusal.Field, refusal.Message));
    }

    [Theory]
    [InlineData("Prima\u0000")]       // the database can't keep it
    [InlineData("Pri\u0007ma")]
    [InlineData("Prima\u001B[0m")]
    [InlineData("Prima\u200B")]
    [InlineData("Prima\u00AD")]
    public void A_note_with_a_control_character_is_refused(string typed) =>
        Assert.Equal("description", Assert.Throws<InvalidValueException>(() => Notes.Valid(typed, "description")).Field);

    [Theory]
    [InlineData("Prima\nde diciembre")]
    [InlineData("Prima\r\nde diciembre")]
    [InlineData("Prima\tde diciembre")]
    public void Line_breaks_and_tabs_are_fine_in_a_note(string typed) => Assert.Equal(typed, Notes.Valid(typed, "description"));
}
