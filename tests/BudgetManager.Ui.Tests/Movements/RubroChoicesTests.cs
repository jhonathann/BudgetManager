using BudgetManager.Contracts.Categories;
using BudgetManager.Domain.Categories;
using BudgetManager.Ui.Movements;

namespace BudgetManager.Ui.Tests.Movements;

/// <summary>How the movement form finds rubros (#25); the screen's tests cover the rest. Names are made up (D12).</summary>
public class RubroChoicesTests
{
    private static readonly RubroChoices Rubros = new(
    [
        new CategoryResponse(Guid.CreateVersion7(), "Ocio", 0m, null,
        [
            new ConceptResponse(Guid.CreateVersion7(), Guid.Empty, "Café", null,
                [new RubroResponse(Guid.CreateVersion7(), Guid.Empty, "Tinto", null), new RubroResponse(Guid.CreateVersion7(), Guid.Empty, "Capuchino", null)]),
        ], "#5BD46A", CategoryKind.Spending),
    ]);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Nothing_typed_matches_every_choice(string? typed) =>
        Assert.Equal(["Tinto", "Capuchino"], RubroChoices.Search(Rubros.Offered(null), typed).Select(r => r.Name));

    [Fact]
    public void Every_word_typed_must_match_the_name_or_the_path() =>
        Assert.Equal(["Capuchino"], RubroChoices.Search(Rubros.Offered(null), " ocio  CAPU ").Select(r => r.Name));
}
