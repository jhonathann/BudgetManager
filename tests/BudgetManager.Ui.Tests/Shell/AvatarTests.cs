using BudgetManager.Ui.Shell;

namespace BudgetManager.Ui.Tests.Shell;

public class AvatarTests
{
    [Theory]
    [InlineData("ana", "A")]
    [InlineData("e\u0301va", "E\u0301")] // an accent typed apart from its letter stays with it
    [InlineData("\U0001F600 Luis", "\U0001F600")] // an emoji is one character to a person, though two chars
    public void An_initial_is_the_first_character_as_a_person_sees_it(string name, string initial) =>
        Assert.Equal(initial, Avatar.Initial(name));
}
