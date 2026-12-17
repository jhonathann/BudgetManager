using BudgetManager.Contracts.Categories;
using BudgetManager.Domain.Categories;
using BudgetManager.Domain.Refusals;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace BudgetManager.Infrastructure.Categories;

/// <summary>
/// The category tree (D17): categories → concepts → rubros. Archive, don't delete:
/// <list type="bullet">
/// <item>Names are unique among the active items under one parent, ignoring upper and lower case (the database's
/// unique indexes, under a case-insensitive collation, decide, so two people adding the same name at once can't
/// both succeed).</item>
/// <item>Only active items change. Archiving an item archives everything active under it, at the same moment;
/// restoring it brings back what was archived with it (anything archived on its own earlier stays archived), and
/// needs an active parent and a free name. A category keeps its balance when archived (the monthly view shows it
/// while it isn't zero).</item>
/// <item>New, moved and restored items go last among their siblings; an order lists every active sibling once.</item>
/// <item>A change that needs an active parent holds the parent (a shared lock) until it is saved, so archiving the
/// parent at the same moment waits for it and archives the new item too, or goes first and the change is refused.</item>
/// </list>
/// </summary>
public sealed class CategoryTree(BudgetDbContext db, TimeProvider time)
{
    private const string NameField = "name";
    private const string OpeningBalanceField = "openingBalance";

    /// <summary>The whole tree in the family's order: active items only, or archived ones too.</summary>
    public async Task<IReadOnlyList<CategoryResponse>> ListAsync(bool includeArchived, CancellationToken cancellationToken)
    {
        var categories = await db.Categories.AsNoTracking().Where(c => includeArchived || c.ArchivedAt == null)
            .OrderBy(c => c.SortOrder).ThenBy(c => c.Name).ThenBy(c => c.Id).ToListAsync(cancellationToken);
        var concepts = (await db.Concepts.AsNoTracking().Where(c => includeArchived || c.ArchivedAt == null)
            .OrderBy(c => c.SortOrder).ThenBy(c => c.Name).ThenBy(c => c.Id).ToListAsync(cancellationToken)).ToLookup(c => c.CategoryId);
        var rubros = (await db.Rubros.AsNoTracking().Where(r => includeArchived || r.ArchivedAt == null)
            .OrderBy(r => r.SortOrder).ThenBy(r => r.Name).ThenBy(r => r.Id).ToListAsync(cancellationToken)).ToLookup(r => r.ConceptId);

        return [.. categories.Select(c => new CategoryResponse(c.Id, c.Name, c.OpeningBalance, c.ArchivedAt,
            [.. concepts[c.Id].Select(k => new ConceptResponse(k.Id, k.CategoryId, k.Name, k.ArchivedAt,
                [.. rubros[k.Id].Select(r => new RubroResponse(r.Id, r.ConceptId, r.Name, r.ArchivedAt))]))]))];
    }

    // ---- Categories

    public async Task<CategoryResponse> AddCategoryAsync(string? name, decimal openingBalance, CancellationToken cancellationToken)
    {
        var category = new Category
        {
            Name = Names.Valid(name, field: NameField, what: "category name"),
            OpeningBalance = Amounts.Valid(openingBalance, field: OpeningBalanceField, what: "opening balance"),
            SortOrder = await NextAsync(db.Categories.Where(c => c.ArchivedAt == null).Select(c => (int?)c.SortOrder), cancellationToken),
            CreatedAt = time.GetUtcNow(),
        };
        await AddAsync(category, $"There's already a category named '{category.Name}'.", cancellationToken);
        return new CategoryResponse(category.Id, category.Name, category.OpeningBalance, null, []);
    }

    /// <summary>Renames an active category and sets its opening balance.</summary>
    public async Task UpdateCategoryAsync(Guid id, string? name, decimal openingBalance, CancellationToken cancellationToken)
    {
        var newName = Names.Valid(name, field: NameField, what: "category name");
        var balance = Amounts.Valid(openingBalance, field: OpeningBalanceField, what: "opening balance");
        var updated = await NamedAsync(
            () => db.Categories.Where(c => c.Id == id && c.ArchivedAt == null)
                .ExecuteUpdateAsync(set => set.SetProperty(c => c.Name, newName).SetProperty(c => c.OpeningBalance, balance), cancellationToken),
            $"There's already a category named '{newName}'.", NameField);
        await RefuseUnlessChangedAsync(updated, () => db.Categories.AnyAsync(c => c.Id == id, cancellationToken), "category");
    }

    public Task ReorderCategoriesAsync(IReadOnlyList<Guid> ids, CancellationToken cancellationToken) =>
        ReorderAsync(
            $"SELECT id AS \"Value\" FROM categories WHERE archived_at IS NULL ORDER BY id FOR UPDATE",
            ids, (id, order) => db.Categories.Where(c => c.Id == id).ExecuteUpdateAsync(set => set.SetProperty(c => c.SortOrder, order), cancellationToken),
            hold: null, cancellationToken);

    /// <summary>Archives a category and everything active under it. Archiving an archived one changes nothing.</summary>
    public async Task ArchiveCategoryAsync(Guid id, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (await db.Categories.Where(c => c.Id == id && c.ArchivedAt == null).ExecuteUpdateAsync(set => set.SetProperty(c => c.ArchivedAt, now), cancellationToken) == 0)
        {
            await RefuseUnlessExistsAsync(db.Categories.AnyAsync(c => c.Id == id, cancellationToken), "category");
            return;
        }

        await db.Concepts.Where(c => c.CategoryId == id && c.ArchivedAt == null).ExecuteUpdateAsync(set => set.SetProperty(c => c.ArchivedAt, now), cancellationToken);
        await db.Rubros.Where(r => r.Concept.CategoryId == id && r.ArchivedAt == null).ExecuteUpdateAsync(set => set.SetProperty(r => r.ArchivedAt, now), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>Restores a category, last in the list, with what was archived with it. Restoring an active one changes nothing.</summary>
    public async Task RestoreCategoryAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var category = await db.Categories.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, cancellationToken)
            ?? throw new NotFoundException("No such category.");
        if (category.ArchivedAt is not { } archivedAt)
        {
            return;
        }

        var order = await NextAsync(db.Categories.Where(c => c.ArchivedAt == null).Select(c => (int?)c.SortOrder), cancellationToken);
        await NamedAsync(
            () => db.Categories.Where(c => c.Id == id && c.ArchivedAt == archivedAt)
                .ExecuteUpdateAsync(set => set.SetProperty(c => c.ArchivedAt, (DateTimeOffset?)null).SetProperty(c => c.SortOrder, order), cancellationToken),
            $"There's already an active category named '{category.Name}': rename one of them first.", field: null);
        await db.Concepts.Where(c => c.CategoryId == id && c.ArchivedAt == archivedAt)
            .ExecuteUpdateAsync(set => set.SetProperty(c => c.ArchivedAt, (DateTimeOffset?)null), cancellationToken);
        await db.Rubros.Where(r => r.Concept.CategoryId == id && r.ArchivedAt == archivedAt)
            .ExecuteUpdateAsync(set => set.SetProperty(r => r.ArchivedAt, (DateTimeOffset?)null), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    // ---- Concepts

    public async Task<ConceptResponse> AddConceptAsync(Guid categoryId, string? name, CancellationToken cancellationToken)
    {
        var conceptName = Names.Valid(name, field: NameField, what: "concept name");
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await HoldCategoryAsync(categoryId, cancellationToken);
        var concept = new Concept
        {
            CategoryId = categoryId,
            Name = conceptName,
            SortOrder = await NextAsync(db.Concepts.Where(c => c.CategoryId == categoryId && c.ArchivedAt == null).Select(c => (int?)c.SortOrder), cancellationToken),
            CreatedAt = time.GetUtcNow(),
        };
        await AddAsync(concept, $"This category already has a concept named '{concept.Name}'.", cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new ConceptResponse(concept.Id, concept.CategoryId, concept.Name, null, []);
    }

    /// <summary>Renames an active concept and moves it under another active category (last there), in one edit.</summary>
    public async Task UpdateConceptAsync(Guid id, string? name, Guid categoryId, CancellationToken cancellationToken)
    {
        var newName = Names.Valid(name, field: NameField, what: "concept name");
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var current = await db.Concepts.AsNoTracking().Where(c => c.Id == id).Select(c => (Guid?)c.CategoryId).SingleOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException("No such concept.");
        var moving = current != categoryId;
        if (moving)
        {
            await HoldCategoryAsync(categoryId, cancellationToken);
        }

        var order = moving
            ? await NextAsync(db.Concepts.Where(c => c.CategoryId == categoryId && c.ArchivedAt == null).Select(c => (int?)c.SortOrder), cancellationToken)
            : (int?)null;
        var updated = await NamedAsync(
            () => db.Concepts.Where(c => c.Id == id && c.ArchivedAt == null).ExecuteUpdateAsync(
                set => set.SetProperty(c => c.Name, newName).SetProperty(c => c.CategoryId, categoryId).SetProperty(c => c.SortOrder, c => order ?? c.SortOrder),
                cancellationToken),
            $"That category already has a concept named '{newName}'.", NameField);
        await RefuseUnlessChangedAsync(updated, () => db.Concepts.AnyAsync(c => c.Id == id, cancellationToken), "concept");
        await transaction.CommitAsync(cancellationToken);
    }

    public Task ReorderConceptsAsync(Guid categoryId, IReadOnlyList<Guid> ids, CancellationToken cancellationToken) =>
        ReorderAsync(
            $"SELECT id AS \"Value\" FROM concepts WHERE category_id = {categoryId} AND archived_at IS NULL ORDER BY id FOR UPDATE",
            ids, (id, order) => db.Concepts.Where(c => c.Id == id).ExecuteUpdateAsync(set => set.SetProperty(c => c.SortOrder, order), cancellationToken),
            hold: () => HoldCategoryAsync(categoryId, cancellationToken), cancellationToken);

    /// <summary>Archives a concept and its active rubros. Archiving an archived one changes nothing.</summary>
    public async Task ArchiveConceptAsync(Guid id, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (await db.Concepts.Where(c => c.Id == id && c.ArchivedAt == null).ExecuteUpdateAsync(set => set.SetProperty(c => c.ArchivedAt, now), cancellationToken) == 0)
        {
            await RefuseUnlessExistsAsync(db.Concepts.AnyAsync(c => c.Id == id, cancellationToken), "concept");
            return;
        }

        await db.Rubros.Where(r => r.ConceptId == id && r.ArchivedAt == null).ExecuteUpdateAsync(set => set.SetProperty(r => r.ArchivedAt, now), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>Restores a concept, last in its category, with the rubros archived with it. Its category must be active.</summary>
    public async Task RestoreConceptAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var concept = await db.Concepts.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, cancellationToken)
            ?? throw new NotFoundException("No such concept.");
        if (concept.ArchivedAt is not { } archivedAt)
        {
            return;
        }

        await HoldCategoryAsync(concept.CategoryId, cancellationToken);
        var order = await NextAsync(db.Concepts.Where(c => c.CategoryId == concept.CategoryId && c.ArchivedAt == null).Select(c => (int?)c.SortOrder), cancellationToken);
        await NamedAsync(
            () => db.Concepts.Where(c => c.Id == id && c.ArchivedAt == archivedAt)
                .ExecuteUpdateAsync(set => set.SetProperty(c => c.ArchivedAt, (DateTimeOffset?)null).SetProperty(c => c.SortOrder, order), cancellationToken),
            $"Its category already has an active concept named '{concept.Name}': rename one of them first.", field: null);
        await db.Rubros.Where(r => r.ConceptId == id && r.ArchivedAt == archivedAt)
            .ExecuteUpdateAsync(set => set.SetProperty(r => r.ArchivedAt, (DateTimeOffset?)null), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    // ---- Rubros

    public async Task<RubroResponse> AddRubroAsync(Guid conceptId, string? name, CancellationToken cancellationToken)
    {
        var rubroName = Names.Valid(name, field: NameField, what: "rubro name");
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await HoldConceptAsync(conceptId, cancellationToken);
        var rubro = new Rubro
        {
            ConceptId = conceptId,
            Name = rubroName,
            SortOrder = await NextAsync(db.Rubros.Where(r => r.ConceptId == conceptId && r.ArchivedAt == null).Select(r => (int?)r.SortOrder), cancellationToken),
            CreatedAt = time.GetUtcNow(),
        };
        await AddAsync(rubro, $"This concept already has a rubro named '{rubro.Name}'.", cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new RubroResponse(rubro.Id, rubro.ConceptId, rubro.Name, null);
    }

    /// <summary>Renames an active rubro and moves it under another active concept (last there), in one edit.</summary>
    public async Task UpdateRubroAsync(Guid id, string? name, Guid conceptId, CancellationToken cancellationToken)
    {
        var newName = Names.Valid(name, field: NameField, what: "rubro name");
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var current = await db.Rubros.AsNoTracking().Where(r => r.Id == id).Select(r => (Guid?)r.ConceptId).SingleOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException("No such rubro.");
        var moving = current != conceptId;
        if (moving)
        {
            await HoldConceptAsync(conceptId, cancellationToken);
        }

        var order = moving
            ? await NextAsync(db.Rubros.Where(r => r.ConceptId == conceptId && r.ArchivedAt == null).Select(r => (int?)r.SortOrder), cancellationToken)
            : (int?)null;
        var updated = await NamedAsync(
            () => db.Rubros.Where(r => r.Id == id && r.ArchivedAt == null).ExecuteUpdateAsync(
                set => set.SetProperty(r => r.Name, newName).SetProperty(r => r.ConceptId, conceptId).SetProperty(r => r.SortOrder, r => order ?? r.SortOrder),
                cancellationToken),
            $"That concept already has a rubro named '{newName}'.", NameField);
        await RefuseUnlessChangedAsync(updated, () => db.Rubros.AnyAsync(r => r.Id == id, cancellationToken), "rubro");
        await transaction.CommitAsync(cancellationToken);
    }

    public Task ReorderRubrosAsync(Guid conceptId, IReadOnlyList<Guid> ids, CancellationToken cancellationToken) =>
        ReorderAsync(
            $"SELECT id AS \"Value\" FROM rubros WHERE concept_id = {conceptId} AND archived_at IS NULL ORDER BY id FOR UPDATE",
            ids, (id, order) => db.Rubros.Where(r => r.Id == id).ExecuteUpdateAsync(set => set.SetProperty(r => r.SortOrder, order), cancellationToken),
            hold: () => HoldConceptAsync(conceptId, cancellationToken), cancellationToken);

    /// <summary>Archives a rubro. Archiving an archived one changes nothing.</summary>
    public async Task ArchiveRubroAsync(Guid id, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        if (await db.Rubros.Where(r => r.Id == id && r.ArchivedAt == null).ExecuteUpdateAsync(set => set.SetProperty(r => r.ArchivedAt, now), cancellationToken) == 0)
        {
            await RefuseUnlessExistsAsync(db.Rubros.AnyAsync(r => r.Id == id, cancellationToken), "rubro");
        }
    }

    /// <summary>Restores a rubro, last in its concept. Its concept must be active.</summary>
    public async Task RestoreRubroAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var rubro = await db.Rubros.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id, cancellationToken)
            ?? throw new NotFoundException("No such rubro.");
        if (rubro.ArchivedAt is not { } archivedAt)
        {
            return;
        }

        await HoldConceptAsync(rubro.ConceptId, cancellationToken);
        var order = await NextAsync(db.Rubros.Where(r => r.ConceptId == rubro.ConceptId && r.ArchivedAt == null).Select(r => (int?)r.SortOrder), cancellationToken);
        await NamedAsync(
            () => db.Rubros.Where(r => r.Id == id && r.ArchivedAt == archivedAt)
                .ExecuteUpdateAsync(set => set.SetProperty(r => r.ArchivedAt, (DateTimeOffset?)null).SetProperty(r => r.SortOrder, order), cancellationToken),
            $"Its concept already has an active rubro named '{rubro.Name}': rename one of them first.", field: null);
        await transaction.CommitAsync(cancellationToken);
    }

    // ---- Shared steps

    /// <summary>Holds an active category (a shared lock) until the transaction ends, or refuses: unknown, or archived.</summary>
    private async Task HoldCategoryAsync(Guid id, CancellationToken cancellationToken)
    {
        var held = await db.Database.SqlQuery<int>($"SELECT 1 AS \"Value\" FROM categories WHERE id = {id} AND archived_at IS NULL FOR SHARE").ToListAsync(cancellationToken);
        if (held.Count == 0)
        {
            await RefuseUnlessExistsAsync(db.Categories.AnyAsync(c => c.Id == id, cancellationToken), "category");
            throw new ConflictException("That category is archived: restore it first.");
        }
    }

    /// <summary>Holds an active concept (a shared lock) until the transaction ends, or refuses: unknown, or archived.</summary>
    private async Task HoldConceptAsync(Guid id, CancellationToken cancellationToken)
    {
        var held = await db.Database.SqlQuery<int>($"SELECT 1 AS \"Value\" FROM concepts WHERE id = {id} AND archived_at IS NULL FOR SHARE").ToListAsync(cancellationToken);
        if (held.Count == 0)
        {
            await RefuseUnlessExistsAsync(db.Concepts.AnyAsync(c => c.Id == id, cancellationToken), "concept");
            throw new ConflictException("That concept is archived: restore it first.");
        }
    }

    /// <summary>
    /// Sets a new order: locks the active siblings (and holds their parent), checks the order lists each once, then
    /// numbers them.
    /// </summary>
    private async Task ReorderAsync(FormattableString lockSiblings, IReadOnlyList<Guid> ids, Func<Guid, int, Task<int>> setOrder, Func<Task>? hold, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (hold is not null)
        {
            await hold();
        }

        TreeOrder.Check(await db.Database.SqlQuery<Guid>(lockSiblings).ToListAsync(cancellationToken), ids);
        for (var i = 0; i < ids.Count; i++)
        {
            await setOrder(ids[i], i);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>The order after the last of these siblings (0 for the first).</summary>
    private static async Task<int> NextAsync(IQueryable<int?> siblingOrders, CancellationToken cancellationToken) =>
        (await siblingOrders.MaxAsync(cancellationToken) ?? -1) + 1;

    /// <summary>Saves a new item; a name already taken among its active siblings is refused, under the name field.</summary>
    private async Task AddAsync(object item, string taken, CancellationToken cancellationToken)
    {
        db.Add(item);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException error) when (IsNameTaken(error.InnerException))
        {
            throw new ConflictException(taken, NameField);
        }
        finally
        {
            db.Entry(item).State = EntityState.Detached; // nothing tracked outlives the call
        }
    }

    /// <summary>Runs a change; a name it makes clash with an active sibling's (the unique index says so) is refused.</summary>
    private static async Task<int> NamedAsync(Func<Task<int>> change, string taken, string? field)
    {
        try
        {
            return await change();
        }
        catch (PostgresException error) when (IsNameTaken(error))
        {
            throw new ConflictException(taken, field);
        }
    }

    /// <summary>Nothing was updated: the item is unknown (404) or archived (409, only active items change).</summary>
    private static async Task RefuseUnlessChangedAsync(int updated, Func<Task<bool>> exists, string what)
    {
        if (updated == 0)
        {
            await RefuseUnlessExistsAsync(exists(), what);
            throw new ConflictException($"That {what} is archived: restore it first.");
        }
    }

    private static async Task RefuseUnlessExistsAsync(Task<bool> exists, string what)
    {
        if (!await exists)
        {
            throw new NotFoundException($"No such {what}.");
        }
    }

    /// <summary>Only the name indexes are unique here (ids are new UUIDs), so a unique violation is a name taken.</summary>
    private static bool IsNameTaken(Exception? error) => error is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };
}
