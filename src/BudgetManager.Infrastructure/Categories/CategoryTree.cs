using System.Data;
using System.Linq.Expressions;
using BudgetManager.Contracts;
using BudgetManager.Contracts.Categories;
using BudgetManager.Domain.Categories;
using BudgetManager.Domain.Refusals;
using BudgetManager.Domain.Wealth;
using BudgetManager.Infrastructure.Persistence;
using BudgetManager.Infrastructure.Wealth;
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
/// <item>New, moved and restored items go last among their siblings; an order lists every active sibling once.
/// Two of them placed under one parent at the same moment can share a position; the list then orders them by
/// name, and the next reorder numbers them apart.</item>
/// <item>A change that needs an active parent holds the parent (a shared lock) until it is saved, so archiving the
/// parent at the same moment waits for it and archives the item too, or goes first and the change is refused.
/// Parent rows are always locked before their children's, so these never deadlock.</item>
/// </list>
/// </summary>
public sealed class CategoryTree(BudgetDbContext db, TimeProvider time)
{
    private static readonly string NameField = ContractJson.FieldName(nameof(CategoryRequest.Name));
    private static readonly string OpeningBalanceField = ContractJson.FieldName(nameof(CategoryRequest.OpeningBalance));
    private static readonly string ColorField = ContractJson.FieldName(nameof(CategoryRequest.Color));
    private static readonly string CategoryIdField = ContractJson.FieldName(nameof(EditConceptRequest.CategoryId));
    private static readonly string ConceptIdField = ContractJson.FieldName(nameof(EditRubroRequest.ConceptId));
    private static readonly string FedAccountField = ContractJson.FieldName(nameof(EditRubroRequest.FedAccountId));

    /// <summary>The unique indexes that keep names apart (data-model.md), and the level each guards; no other unique index is a name taken.</summary>
    private static readonly Dictionary<string, string> NameIndexes = new(StringComparer.Ordinal)
    {
        ["ix_categories_name"] = "category",
        ["ix_concepts_category_id_name"] = "concept",
        ["ix_rubros_concept_id_name"] = "rubro",
    };

    /// <summary>The whole tree in the family's order, read as one snapshot: active items only, or archived ones too.</summary>
    public async Task<IReadOnlyList<CategoryResponse>> ListAsync(bool includeArchived, CancellationToken cancellationToken)
    {
        await using var snapshot = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        var categories = await db.Categories.AsNoTracking().Where(c => includeArchived || c.ArchivedAt == null)
            .InFamilyOrder().ToListAsync(cancellationToken);
        var concepts = (await db.Concepts.AsNoTracking().Where(c => includeArchived || c.ArchivedAt == null)
            .InFamilyOrder().ToListAsync(cancellationToken)).ToLookup(c => c.CategoryId);
        var rubros = (await db.Rubros.AsNoTracking().Where(r => includeArchived || r.ArchivedAt == null)
            .InFamilyOrder().ToListAsync(cancellationToken)).ToLookup(r => r.ConceptId);

        return [.. categories.Select(c => Response(c, concepts[c.Id].Select(k => Response(k, rubros[k.Id].Select(Response)))))];
    }

    // ---- Categories

    /// <summary>
    /// Adds a category, last. Without a colour it gets the first one no active category uses, and without a kind it
    /// is «Del mes» (#91).
    /// </summary>
    public async Task<CategoryResponse> AddCategoryAsync(CategoryValues values, CancellationToken cancellationToken)
    {
        var category = new Category
        {
            Name = Names.Valid(values.Name, field: NameField, what: "category name"),
            OpeningBalance = Amounts.Valid(values.OpeningBalance, field: OpeningBalanceField),
            Color = values.Color is null
                ? CategoryColors.FirstFree(await ActiveColorsAsync(cancellationToken))
                : CategoryColors.Valid(values.Color, ColorField),
            Kind = values.Kind ?? CategoryKind.Spending,
            SortOrder = await NextCategoryOrderAsync(cancellationToken),
            CreatedAt = time.GetUtcNow(),
        };
        await AddAsync(category, $"There's already a category named '{category.Name}'.", cancellationToken);
        return Response(category, []);
    }

    /// <summary>
    /// Renames an active category and sets its opening balance, and its colour and kind when given (null keeps
    /// them). Returns whether the balance changed.
    /// </summary>
    public async Task<bool> UpdateCategoryAsync(Guid id, CategoryValues values, CancellationToken cancellationToken)
    {
        var newName = Names.Valid(values.Name, field: NameField, what: "category name");
        var balance = Amounts.Valid(values.OpeningBalance, field: OpeningBalanceField);
        var newColor = values.Color is null ? null : CategoryColors.Valid(values.Color, ColorField);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var before = await db.Database.SqlQuery<decimal>(
            $"SELECT opening_balance AS \"Value\" FROM categories WHERE id = {id} FOR NO KEY UPDATE").ToListAsync(cancellationToken);
        var updated = await NamedAsync(
            () => db.Categories.Where(c => c.Id == id && c.ArchivedAt == null)
                .ExecuteUpdateAsync(
                    set =>
                    {
                        set.SetProperty(c => c.Name, newName).SetProperty(c => c.OpeningBalance, balance);
                        if (newColor is not null)
                        {
                            set.SetProperty(c => c.Color, newColor);
                        }

                        if (values.Kind is { } kind)
                        {
                            set.SetProperty(c => c.Kind, kind);
                        }
                    },
                    cancellationToken),
            $"There's already a category named '{newName}'.", NameField);
        await RefuseUnlessChangedAsync(updated, () => db.Categories.AnyAsync(c => c.Id == id, cancellationToken), "category");
        if (values.Kind is { } newKind && !CategoryKinds.FeedsAccounts(newKind))
        {
            await ClearFedAccountsAsync(r => r.Concept.CategoryId == id, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return before.Single() != balance;
    }

    public Task ReorderCategoriesAsync(IReadOnlyList<Guid> ids, CancellationToken cancellationToken) =>
        ReorderAsync(
            $"SELECT id AS \"Value\" FROM categories WHERE archived_at IS NULL ORDER BY id FOR NO KEY UPDATE",
            ids, (id, order) => db.Categories.Where(c => c.Id == id).ExecuteUpdateAsync(set => set.SetProperty(c => c.SortOrder, order), cancellationToken),
            hold: null, cancellationToken);

    /// <summary>Archives a category and everything active under it. Returns false if it was archived already.</summary>
    public async Task<bool> ArchiveCategoryAsync(Guid id, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (await db.Categories.Where(c => c.Id == id && c.ArchivedAt == null).ExecuteUpdateAsync(set => set.SetProperty(c => c.ArchivedAt, now), cancellationToken) == 0)
        {
            await RefuseUnlessExistsAsync(db.Categories.AnyAsync(c => c.Id == id, cancellationToken), "category");
            return false;
        }

        await db.Concepts.Where(c => c.CategoryId == id && c.ArchivedAt == null).ExecuteUpdateAsync(set => set.SetProperty(c => c.ArchivedAt, now), cancellationToken);
        await db.Rubros.Where(r => r.Concept.CategoryId == id && r.ArchivedAt == null).ExecuteUpdateAsync(set => set.SetProperty(r => r.ArchivedAt, now), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    /// <summary>
    /// Restores a category, last in the list, with what was archived with it. Returns false if it was active already.
    /// </summary>
    public async Task<bool> RestoreCategoryAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var category = await db.Categories.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, cancellationToken)
            ?? throw new NotFoundException("No such category.");
        if (category.ArchivedAt is not { } archivedAt)
        {
            return false;
        }

        var order = await NextCategoryOrderAsync(cancellationToken);
        var restored = await NamedAsync(
            () => db.Categories.Where(c => c.Id == id && c.ArchivedAt == archivedAt)
                .ExecuteUpdateAsync(set => set.SetProperty(c => c.ArchivedAt, (DateTimeOffset?)null).SetProperty(c => c.SortOrder, order), cancellationToken),
            $"There's already an active category named '{category.Name}': rename one of them first.", field: null);
        if (restored == 0)
        {
            return false; // another restore got there first
        }

        await db.Concepts.Where(c => c.CategoryId == id && c.ArchivedAt == archivedAt)
            .ExecuteUpdateAsync(set => set.SetProperty(c => c.ArchivedAt, (DateTimeOffset?)null), cancellationToken);
        await db.Rubros.Where(r => r.Concept.CategoryId == id && r.ArchivedAt == archivedAt)
            .ExecuteUpdateAsync(set => set.SetProperty(r => r.ArchivedAt, (DateTimeOffset?)null), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    // ---- Concepts

    public async Task<ConceptResponse> AddConceptAsync(Guid categoryId, string? name, CancellationToken cancellationToken)
    {
        var conceptName = Names.Valid(name, field: NameField, what: "concept name");
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await HoldCategoryAsync(categoryId, targetField: null, cancellationToken);
        var concept = new Concept
        {
            CategoryId = categoryId,
            Name = conceptName,
            SortOrder = await NextConceptOrderAsync(categoryId, cancellationToken),
            CreatedAt = time.GetUtcNow(),
        };
        await AddAsync(concept, $"This category already has a concept named '{concept.Name}'.", cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Response(concept, []);
    }

    /// <summary>
    /// Renames an active concept and moves it under another active category (last there), in one edit. The target
    /// category is held even when it's the concept's own, so a rename can't land under a category archived meanwhile.
    /// The target is checked first: a missing target is refused (409) even when the concept is missing too.
    /// </summary>
    public async Task UpdateConceptAsync(Guid id, string? name, Guid categoryId, CancellationToken cancellationToken)
    {
        var newName = Names.Valid(name, field: NameField, what: "concept name");
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await HoldCategoryAsync(categoryId, targetField: CategoryIdField, cancellationToken);
        var last = await NextConceptOrderAsync(categoryId, cancellationToken);
        var updated = await NamedAsync(
            () => db.Concepts.Where(c => c.Id == id && c.ArchivedAt == null).ExecuteUpdateAsync(
                set => set.SetProperty(c => c.Name, newName)
                    .SetProperty(c => c.SortOrder, c => c.CategoryId == categoryId ? c.SortOrder : last) // moved: last there
                    .SetProperty(c => c.CategoryId, categoryId),
                cancellationToken),
            $"That category already has a concept named '{newName}'.", NameField);
        await RefuseUnlessChangedAsync(updated, () => db.Concepts.AnyAsync(c => c.Id == id, cancellationToken), "concept");
        if (!CategoryKinds.FeedsAccounts(await db.Categories.Where(c => c.Id == categoryId).Select(c => c.Kind).SingleAsync(cancellationToken)))
        {
            await ClearFedAccountsAsync(r => r.ConceptId == id, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    public Task ReorderConceptsAsync(Guid categoryId, IReadOnlyList<Guid> ids, CancellationToken cancellationToken) =>
        ReorderAsync(
            $"SELECT id AS \"Value\" FROM concepts WHERE category_id = {categoryId} AND archived_at IS NULL ORDER BY id FOR NO KEY UPDATE",
            ids, (id, order) => db.Concepts.Where(c => c.Id == id).ExecuteUpdateAsync(set => set.SetProperty(c => c.SortOrder, order), cancellationToken),
            hold: () => HoldCategoryAsync(categoryId, targetField: null, cancellationToken), cancellationToken);

    /// <summary>Archives a concept and its active rubros. Returns false if it was archived already.</summary>
    public async Task<bool> ArchiveConceptAsync(Guid id, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (await db.Concepts.Where(c => c.Id == id && c.ArchivedAt == null).ExecuteUpdateAsync(set => set.SetProperty(c => c.ArchivedAt, now), cancellationToken) == 0)
        {
            await RefuseUnlessExistsAsync(db.Concepts.AnyAsync(c => c.Id == id, cancellationToken), "concept");
            return false;
        }

        await db.Rubros.Where(r => r.ConceptId == id && r.ArchivedAt == null).ExecuteUpdateAsync(set => set.SetProperty(r => r.ArchivedAt, now), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    /// <summary>
    /// Restores a concept, last in its category, with the rubros archived with it. Its category must be active.
    /// Returns false if it was active already.
    /// </summary>
    public async Task<bool> RestoreConceptAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var concept = await db.Concepts.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, cancellationToken)
            ?? throw new NotFoundException("No such concept.");
        if (concept.ArchivedAt is not { } archivedAt)
        {
            return false;
        }

        await HoldCategoryAsync(concept.CategoryId, targetField: null, cancellationToken);
        var order = await NextConceptOrderAsync(concept.CategoryId, cancellationToken);
        var restored = await NamedAsync(
            () => db.Concepts.Where(c => c.Id == id && c.ArchivedAt == archivedAt)
                .ExecuteUpdateAsync(set => set.SetProperty(c => c.ArchivedAt, (DateTimeOffset?)null).SetProperty(c => c.SortOrder, order), cancellationToken),
            $"Its category already has an active concept named '{concept.Name}': rename one of them first.", field: null);
        if (restored == 0)
        {
            return false; // another restore got there first
        }

        await db.Rubros.Where(r => r.ConceptId == id && r.ArchivedAt == archivedAt)
            .ExecuteUpdateAsync(set => set.SetProperty(r => r.ArchivedAt, (DateTimeOffset?)null), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    // ---- Rubros

    public async Task<RubroResponse> AddRubroAsync(Guid conceptId, string? name, CancellationToken cancellationToken)
    {
        var rubroName = Names.Valid(name, field: NameField, what: "rubro name");
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await HoldConceptAsync(conceptId, targetField: null, cancellationToken);
        var rubro = new Rubro
        {
            ConceptId = conceptId,
            Name = rubroName,
            SortOrder = await NextRubroOrderAsync(conceptId, cancellationToken),
            CreatedAt = time.GetUtcNow(),
        };
        await AddAsync(rubro, $"This concept already has a rubro named '{rubro.Name}'.", cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Response(rubro);
    }

    /// <summary>
    /// Renames an active rubro, moves it under another active concept (last there) and sets the account it feeds, in
    /// one edit. The target concept is held even when it's the rubro's own, so a rename can't land under a concept
    /// archived meanwhile. The target is checked first: a missing target is refused (409) even when the rubro is
    /// missing too.
    /// </summary>
    public async Task UpdateRubroAsync(Guid id, string? name, Guid conceptId, Guid? fedAccountId, CancellationToken cancellationToken)
    {
        var newName = Names.Valid(name, field: NameField, what: "rubro name");
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        // With a link, its category is held before the concept: parents before children, as every write here, so a
        // kind change or an archive at the same moment waits (then clears what it makes wrong) rather than deadlocks.
        var category = fedAccountId is null ? null : await HoldConceptCategoryAsync(conceptId, cancellationToken);
        await HoldConceptAsync(conceptId, targetField: ConceptIdField, cancellationToken);
        if (fedAccountId is { } account)
        {
            await HoldFedAccountAsync(id, conceptId, category!.Value, account, cancellationToken); // a concept not there was refused
        }

        var last = await NextRubroOrderAsync(conceptId, cancellationToken);
        var updated = await NamedAsync(
            () => db.Rubros.Where(r => r.Id == id && r.ArchivedAt == null).ExecuteUpdateAsync(
                set => set.SetProperty(r => r.Name, newName)
                    .SetProperty(r => r.SortOrder, r => r.ConceptId == conceptId ? r.SortOrder : last) // moved: last there
                    .SetProperty(r => r.ConceptId, conceptId)
                    .SetProperty(r => r.FedAccountId, fedAccountId),
                cancellationToken),
            $"That concept already has a rubro named '{newName}'.", NameField);
        await RefuseUnlessChangedAsync(updated, () => db.Rubros.AnyAsync(r => r.Id == id, cancellationToken), "rubro");
        await transaction.CommitAsync(cancellationToken);
    }

    public Task ReorderRubrosAsync(Guid conceptId, IReadOnlyList<Guid> ids, CancellationToken cancellationToken) =>
        ReorderAsync(
            $"SELECT id AS \"Value\" FROM rubros WHERE concept_id = {conceptId} AND archived_at IS NULL ORDER BY id FOR NO KEY UPDATE",
            ids, (id, order) => db.Rubros.Where(r => r.Id == id).ExecuteUpdateAsync(set => set.SetProperty(r => r.SortOrder, order), cancellationToken),
            hold: () => HoldConceptAsync(conceptId, targetField: null, cancellationToken), cancellationToken);

    /// <summary>Archives a rubro. Returns false if it was archived already.</summary>
    public async Task<bool> ArchiveRubroAsync(Guid id, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        if (await db.Rubros.Where(r => r.Id == id && r.ArchivedAt == null).ExecuteUpdateAsync(set => set.SetProperty(r => r.ArchivedAt, now), cancellationToken) == 0)
        {
            await RefuseUnlessExistsAsync(db.Rubros.AnyAsync(r => r.Id == id, cancellationToken), "rubro");
            return false;
        }

        return true;
    }

    /// <summary>Restores a rubro, last in its concept. Its concept must be active. Returns false if it was active already.</summary>
    public async Task<bool> RestoreRubroAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var rubro = await db.Rubros.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id, cancellationToken)
            ?? throw new NotFoundException("No such rubro.");
        if (rubro.ArchivedAt is not { } archivedAt)
        {
            return false;
        }

        await HoldConceptAsync(rubro.ConceptId, targetField: null, cancellationToken);
        var order = await NextRubroOrderAsync(rubro.ConceptId, cancellationToken);
        var restored = await NamedAsync(
            () => db.Rubros.Where(r => r.Id == id && r.ArchivedAt == archivedAt)
                .ExecuteUpdateAsync(set => set.SetProperty(r => r.ArchivedAt, (DateTimeOffset?)null).SetProperty(r => r.SortOrder, order), cancellationToken),
            $"Its concept already has an active rubro named '{rubro.Name}': rename one of them first.", field: null);
        await transaction.CommitAsync(cancellationToken);
        return restored > 0; // 0: another restore got there first
    }

    // ---- Shared steps

    /// <summary>
    /// Holds an active category (a shared lock) until the transaction ends. Otherwise refuses: as the item in the
    /// path (unknown 404, archived 409), or as the target of a move (409 under <paramref name="targetField"/>).
    /// </summary>
    private Task HoldCategoryAsync(Guid id, string? targetField, CancellationToken cancellationToken) =>
        HoldAsync(
            db.Database.SqlQuery<int>($"SELECT 1 AS \"Value\" FROM categories WHERE id = {id} AND archived_at IS NULL FOR SHARE"),
            () => db.Categories.AnyAsync(c => c.Id == id, cancellationToken), "category", targetField, cancellationToken);

    /// <summary>
    /// Only a rubro under a savings category feeds an account (D35, #181), an active one whose return is followed, held
    /// until saved so an archive at the same moment waits; the account it already feeds may stay as it is (it may
    /// have stopped being followed since).
    /// </summary>
    private async Task HoldFedAccountAsync(Guid rubroId, Guid conceptId, Guid heldCategory, Guid accountId, CancellationToken cancellationToken)
    {
        var place = await db.Concepts.Where(c => c.Id == conceptId).Select(c => new { c.CategoryId, c.Category.Kind }).SingleAsync(cancellationToken);
        if (place.CategoryId != heldCategory)
        {
            throw new ConflictException("That concept moved meanwhile.", ConceptIdField); // to a category not held
        }

        if (!CategoryKinds.FeedsAccounts(place.Kind))
        {
            throw new InvalidValueException(FedAccountField, "Only a rubro under a savings category feeds an account.");
        }

        if (await db.Rubros.Where(r => r.Id == rubroId).Select(r => r.FedAccountId).SingleOrDefaultAsync(cancellationToken) == accountId)
        {
            return; // as it was
        }

        // Held active (AccountHolds), so of AccountRules.MayBeFed only its return being followed is left to check.
        if (await AccountHolds.HoldActiveAsync(db, accountId, cancellationToken) is not true)
        {
            throw new ConflictException("Choose an active account whose return is followed.", FedAccountField);
        }
    }

    /// <summary>
    /// The accounts a rubro can feed (#181): active ones whose return is followed, and the one it feeds now (whatever it
    /// is now), by name. Every account is read: a family has a few dozen.
    /// </summary>
    public async Task<RubroAccountsResponse> FeedableAccountsAsync(Guid rubroId, CancellationToken cancellationToken)
    {
        var current = await db.Rubros.Where(r => r.Id == rubroId).Select(r => new { r.FedAccountId }).SingleOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException("No such rubro.");
        var accounts = await db.Accounts.AsNoTracking().OrderBy(a => a.Name).ThenBy(a => a.Id).ToListAsync(cancellationToken);
        return new RubroAccountsResponse(current.FedAccountId,
            [.. accounts.Where(a => AccountRules.MayBeFed(a.FollowsReturn, a.ArchivedAt is not null) || a.Id == current.FedAccountId)
                .Select(a => new FeedableAccountResponse(a.Id, a.Name))]);
    }

    // The concept's category, held FOR SHARE; none for a concept that isn't there (HoldConceptAsync then says why).
    private async Task<Guid?> HoldConceptCategoryAsync(Guid conceptId, CancellationToken cancellationToken)
    {
        var category = await db.Concepts.Where(c => c.Id == conceptId).Select(c => (Guid?)c.CategoryId).SingleOrDefaultAsync(cancellationToken);
        if (category is { } held)
        {
            await db.Database.SqlQuery<int>($"SELECT 1 AS \"Value\" FROM categories WHERE id = {held} FOR SHARE").ToListAsync(cancellationToken);
        }

        return category;
    }

    // A rubro feeds an account only under a savings category: one no longer under one feeds none (the user's choice).
    private Task<int> ClearFedAccountsAsync(Expression<Func<Rubro, bool>> rubros, CancellationToken cancellationToken) =>
        db.Rubros.Where(rubros).Where(r => r.FedAccountId != null)
            .ExecuteUpdateAsync(set => set.SetProperty(r => r.FedAccountId, (Guid?)null), cancellationToken);

    /// <inheritdoc cref="HoldCategoryAsync"/>
    private Task HoldConceptAsync(Guid id, string? targetField, CancellationToken cancellationToken) =>
        HoldAsync(
            db.Database.SqlQuery<int>($"SELECT 1 AS \"Value\" FROM concepts WHERE id = {id} AND archived_at IS NULL FOR SHARE"),
            () => db.Concepts.AnyAsync(c => c.Id == id, cancellationToken), "concept", targetField, cancellationToken);

    private static async Task HoldAsync(IQueryable<int> hold, Func<Task<bool>> exists, string what, string? targetField, CancellationToken cancellationToken)
    {
        if ((await hold.ToListAsync(cancellationToken)).Count > 0)
        {
            return;
        }

        if (targetField is null)
        {
            await RefuseUnlessChangedAsync(0, exists, what);
        }

        throw new ConflictException(
            await exists() ? $"That {what} is archived: restore it first." : $"There's no such {what} to move it to.", targetField);
    }

    /// <summary>
    /// Sets a new order: locks the active siblings (and holds their parent), checks the order lists each once, then
    /// numbers them. The siblings' lock is NO KEY UPDATE, not FOR UPDATE, so rows that only reference them (foreign
    /// keys, e.g. movements on a rubro) aren't held up; changes to their children through this service still wait.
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

    private Task<int> NextCategoryOrderAsync(CancellationToken cancellationToken) =>
        NextAsync(db.Categories.Where(c => c.ArchivedAt == null).Select(c => (int?)c.SortOrder), cancellationToken);

    private Task<int> NextConceptOrderAsync(Guid categoryId, CancellationToken cancellationToken) =>
        NextAsync(db.Concepts.Where(c => c.CategoryId == categoryId && c.ArchivedAt == null).Select(c => (int?)c.SortOrder), cancellationToken);

    private Task<int> NextRubroOrderAsync(Guid conceptId, CancellationToken cancellationToken) =>
        NextAsync(db.Rubros.Where(r => r.ConceptId == conceptId && r.ArchivedAt == null).Select(r => (int?)r.SortOrder), cancellationToken);

    /// <summary>The position after the last of these active siblings (0 for the first).</summary>
    private static async Task<int> NextAsync(IQueryable<int?> siblingOrders, CancellationToken cancellationToken) =>
        (await siblingOrders.MaxAsync(cancellationToken) ?? -1) + 1;

    /// <summary>Saves a new item; a name already taken among its active siblings is refused, under the name field.</summary>
    private Task AddAsync(object item, string taken, CancellationToken cancellationToken) =>
        UniqueRows.AddAsync(db, item, error => IsNameTaken(error), () => new ConflictException(taken, NameField), cancellationToken);

    /// <summary>Runs a change; a name it makes clash with an active sibling's (the unique index says so) is refused.</summary>
    private static Task<int> NamedAsync(Func<Task<int>> change, string taken, string? field) =>
        UniqueRows.ChangeAsync(change, error => IsNameTaken(error), () => new ConflictException(taken, field));

    /// <summary>Nothing was changed: the item is unknown (404) or archived (409, only active items change).</summary>
    private static async Task RefuseUnlessChangedAsync(int changed, Func<Task<bool>> exists, string what)
    {
        if (changed == 0)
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

    /// <summary>
    /// The tree level ("category", "concept" or "rubro") whose name <paramref name="error"/> says is taken (a unique
    /// violation on a name index), or null for any other error.
    /// </summary>
    internal static string? NameTaken(PostgresException? error) =>
        error is { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: { } index } ? NameIndexes.GetValueOrDefault(index) : null;

    private static bool IsNameTaken(Exception? error) => NameTaken(error as PostgresException) is not null;

    private static CategoryResponse Response(Category c, IEnumerable<ConceptResponse> concepts) =>
        new(c.Id, c.Name, c.OpeningBalance, c.ArchivedAt, [.. concepts], c.Color, c.Kind);

    // The colours the active categories have (a new one takes the first none has).
    private Task<List<string>> ActiveColorsAsync(CancellationToken cancellationToken) =>
        db.Categories.Where(c => c.ArchivedAt == null).Select(c => c.Color).ToListAsync(cancellationToken);

    private static ConceptResponse Response(Concept c, IEnumerable<RubroResponse> rubros) =>
        new(c.Id, c.CategoryId, c.Name, c.ArchivedAt, [.. rubros]);

    private static RubroResponse Response(Rubro r) => new(r.Id, r.ConceptId, r.Name, r.ArchivedAt, r.FedAccountId);
}
