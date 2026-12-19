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

        Assert.Equal(("description", "A note has at most 200 characters."), (refusal.Field, refusal.Message));
    }
}
