using BudgetManager.Contracts.Categories;
using BudgetManager.Ui.Auth;
using BudgetManager.Ui.Shell;

namespace BudgetManager.Ui.Movements;

/// <summary>
/// The category tree as it last loaded, kept on the device so the movement form works offline (D6, #110 part 3b): only
/// what the form needs (the categories' opening balances are left out, so they read back as 0), kept through the session
/// (never while signing out or signed out), read back strictly (a tree that isn't whole, or has an id twice, is none).
/// Forgotten with all the device remembers when it signs out (<see cref="IDeviceMemory"/>).
/// </summary>
public sealed class KeptTree(DeviceSession session, IDeviceMemory memory)
{
    /// <summary>The name it is kept under.</summary>
    public const string Memory = "categories";

    public Task KeepAsync(IReadOnlyList<CategoryResponse> tree)
    {
        ArgumentNullException.ThrowIfNull(tree);
        return session.RememberAsync(Memory, KeptText.Write(tree.Select(c => c with { OpeningBalance = 0m })));
    }

    /// <summary>The tree kept, or null: none, or one this app didn't write whole.</summary>
    public async Task<List<CategoryResponse>?> RecallAsync() =>
        KeptText.Read<List<CategoryResponse>>(await memory.RecallAsync(Memory), Whole);

    // Every item there with an id and a name, and no id twice (the form looks rubros up by id).
    private static bool Whole(List<CategoryResponse> tree)
    {
        var ids = new HashSet<Guid>();
        return tree.TrueForAll(category => category is not null && Named(category.Id, category.Name, ids)
            && category.Concepts.All(concept => concept is not null && Named(concept.Id, concept.Name, ids)
                && concept.Rubros.All(rubro => rubro is not null && Named(rubro.Id, rubro.Name, ids))));
    }

    private static bool Named(Guid id, string name, HashSet<Guid> ids) =>
        id != Guid.Empty && !string.IsNullOrWhiteSpace(name) && ids.Add(id);
}
