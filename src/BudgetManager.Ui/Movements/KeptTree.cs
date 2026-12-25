using System.Text.Json;
using BudgetManager.Contracts;
using BudgetManager.Contracts.Categories;
using BudgetManager.Ui.Shell;

namespace BudgetManager.Ui.Movements;

/// <summary>
/// The category tree as it last loaded, kept on the device so the movement form works offline (D6, #110 part 3b): only
/// what the form needs (the categories' opening balances are left out), read back strictly (a tree that isn't whole is
/// none). Forgotten with all the device remembers when it signs out (<see cref="IDeviceMemory"/>).
/// </summary>
public sealed class KeptTree(IDeviceMemory memory)
{
    /// <summary>The name it is kept under.</summary>
    public const string Name = "categories";

    // Every field there, and no null where the contract has none (a list left out would break the form).
    private static readonly JsonSerializerOptions Strict = new(ContractJson.Options)
    {
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
    };

    public Task KeepAsync(IReadOnlyList<CategoryResponse> tree)
    {
        ArgumentNullException.ThrowIfNull(tree);
        return memory.RememberAsync(Name, JsonSerializer.Serialize(tree.Select(c => c with { OpeningBalance = 0m }), ContractJson.Options));
    }

    /// <summary>The tree kept, or null: none, or one this app didn't write whole.</summary>
    public async Task<List<CategoryResponse>?> RecallAsync()
    {
        try
        {
            return await memory.RecallAsync(Name) is { } text
                && JsonSerializer.Deserialize<List<CategoryResponse>>(text, Strict) is { } tree
                && tree.TrueForAll(Whole) // the reader checks fields, not a list's items: each is checked here
                ? tree
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool Whole(CategoryResponse? category) =>
        category is not null && category.Id != Guid.Empty && !string.IsNullOrWhiteSpace(category.Name)
        && category.Concepts.All(concept => concept is not null && concept.Id != Guid.Empty && !string.IsNullOrWhiteSpace(concept.Name)
            && concept.Rubros.All(rubro => rubro is not null && rubro.Id != Guid.Empty && !string.IsNullOrWhiteSpace(rubro.Name)));
}
