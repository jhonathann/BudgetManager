using BudgetManager.Contracts.Import;
using BudgetManager.Domain.Budgeting;
using BudgetManager.Domain.Categories;
using BudgetManager.Domain.Movements;
using BudgetManager.Domain.Refusals;
using BudgetManager.Infrastructure.Categories;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace BudgetManager.Infrastructure.Import;

/// <summary>How many of one level of the tree the import created, and how many it found already there.</summary>
public sealed record TreeTally(int Created, int Matched);

/// <summary>A category that was already there and whose opening balance the import changed.</summary>
public sealed record OpeningBalanceChange(string Category, decimal Before, decimal After);

/// <summary>What an import saved, or would have saved (a dry run, <see cref="Saved"/> false).</summary>
public sealed record ImportSummary(
    DateOnly FirstMonth, DateOnly LastMonth, string LoggedBy, TreeTally Categories, TreeTally Concepts, TreeTally Rubros,
    IReadOnlyList<OpeningBalanceChange> OpeningBalances, int IncomeEntries, decimal IncomeTotal, int Allocations, int Movements,
    decimal MovementsTotal, bool Saved);

/// <summary>
/// The spreadsheet history's import (#27, D30): the file the local reader wrote, applied by the admin tool in one
/// transaction, so it all goes in or nothing does.
/// <list type="bullet">
/// <item>The file is checked first (<see cref="ImportFile"/>), then against the database: every earner, and the member
/// it's logged by, is an active member (named exactly), and nothing is dated on or before the last month imported yet
/// (no income, movement or saved shares: shares saved earlier would move the budget's start, and the opening balances
/// with it). Anything from the following months stays as it is.</item>
/// <item>The tree is matched by name with the active items (<see cref="TreeArrangement"/>): a category already there
/// takes the file's opening balance; the file's items take its order, any other active item keeps its own, after them.
/// Nothing is renamed or archived. A name the database finds taken although the match didn't (written differently,
/// <see cref="TreeNames"/>) is refused clearly.</item>
/// <item>Income and movements are logged by the member named, now, a microsecond apart, so each screen lists a day's rows
/// top-down as the sheet had them: income in the file's order (Ingresos lists the oldest first), movements in reverse
/// (Movimientos lists the newest first). Movements are marked as imported (<see cref="MovementSource.Import"/>).</item>
/// <item>While it runs (about a second), nothing else can write to the tree, the budget, income or movements, nor change
/// a member: the tables are locked (reads go on), so its check still holds when it saves. It waits at most 5 seconds
/// for each lock; that, or a deadlock with an admin's edit at the same moment, is refused as "busy, run it again", with
/// nothing imported (the edit may fail once too). A dry run does everything, then rolls back.</item>
/// </list>
/// </summary>
public sealed class HistoryImport(BudgetDbContext db, TimeProvider time)
{
    /// <summary>Where a refusal about the member it's logged by points: the admin tool's option.</summary>
    private const string LoggedByField = "--by";

    /// <summary>Applies the file, logged by the member named <paramref name="loggedBy"/>; a dry run then rolls back.</summary>
    public async Task<ImportSummary> ApplyAsync(ImportRequest request, string? loggedBy, bool dryRun, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var file = ImportFile.Checked(request, Dates.Today(time));
        var byName = Names.Valid(loggedBy, LoggedByField, "member name");
        var now = AppMadeIds.Now(time);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            await db.Database.ExecuteSqlAsync($"SET LOCAL lock_timeout = '5s'", cancellationToken);
            // Members first, then the rest, always in this order.
            await db.Database.ExecuteSqlAsync($"LOCK TABLE members IN SHARE MODE", cancellationToken);
            await db.Database.ExecuteSqlAsync(
                $"LOCK TABLE categories, concepts, rubros, budget_allocations, income_entries, movements IN SHARE ROW EXCLUSIVE MODE",
                cancellationToken);

            var members = await db.Members.AsNoTracking().Where(m => m.DeactivatedAt == null)
                .ToDictionaryAsync(m => m.DisplayName, m => m.Id, StringComparer.Ordinal, cancellationToken);
            if (!members.TryGetValue(byName, out var by))
            {
                throw new InvalidValueException(LoggedByField, $"No active member is named '{byName}'.");
            }

            if (file.Income.FirstOrDefault(i => i.Earner is not null && !members.ContainsKey(i.Earner)) is { } unknown)
            {
                throw new InvalidValueException(unknown.EarnerField, $"No active member is named '{unknown.Earner}'.");
            }

            await RefuseIfHistoryAsync(file, cancellationToken);
            var tree = await ArrangeTreeAsync(file, now, cancellationToken);
            db.BudgetAllocations.AddRange(file.Allocations.Select(a => new BudgetAllocation { Month = a.Month, CategoryId = tree.Categories[a.Category].Id, Share = a.Share }));
            db.IncomeEntries.AddRange(file.Income.Select((i, row) => new IncomeEntry
            {
                MemberId = i.Earner is null ? null : members[i.Earner],
                Kind = i.Kind,
                ReceivedOn = i.ReceivedOn,
                Amount = i.Amount,
                CreatedBy = by,
                CreatedAt = InFileOrder(now, row),
            }));
            db.Movements.AddRange(file.Movements.Select((m, row) => new Movement
            {
                RubroId = tree.RubroIds[(m.Category, m.Concept, m.Rubro)],
                OccurredOn = m.OccurredOn,
                Amount = m.Amount,
                Source = MovementSource.Import,
                CreatedBy = by,
                CreatedAt = InFileOrder(now, file.Movements.Count - 1 - row), // Movimientos lists a day's newest first
            }));
            await db.SaveChangesAsync(cancellationToken);

            if (!dryRun)
            {
                await transaction.CommitAsync(cancellationToken);
            }

            return new ImportSummary(
                file.FirstMonth, file.LastMonth, byName, tree.CategoryTally, tree.ConceptTally, tree.RubroTally, tree.Changes,
                file.Income.Count, file.Income.Sum(i => i.Amount), file.Allocations.Count, file.Movements.Count, file.Movements.Sum(m => m.Amount),
                Saved: !dryRun);
        }
        catch (Exception exception) when (Failure(exception) is { SqlState: PostgresErrorCodes.LockNotAvailable or PostgresErrorCodes.DeadlockDetected } busy)
        {
            throw new ConflictException("The app was busy (someone was saving at that moment), so nothing could be imported. Run it again.", inner: busy);
        }
        catch (Exception exception) when (Failure(exception) is { } clash && CategoryTree.NameTaken(clash) is { } level)
        {
            throw new ConflictException(
                $"A {level} name in the file clashes with another one under the same parent, in the file or already in the app, that looks " +
                "the same but is written differently (an accent typed as a separate mark, say): rename one of them.",
                inner: clash); // the database's error only, not the save's tracked rows (the file's names and amounts)
        }
        finally
        {
            db.ChangeTracker.Clear(); // nothing tracked outlives the call; a dry run's transaction rolls back when disposed
        }
    }

    /// <summary>The failure PostgreSQL reported, directly or wrapped (by EF Core's save, and its execution strategy around it).</summary>
    private static PostgresException? Failure(Exception? exception) => exception switch
    {
        null => null,
        PostgresException failure => failure,
        _ => Failure(exception.InnerException),
    };

    /// <summary>Now, plus a microsecond per step (PostgreSQL keeps microseconds).</summary>
    private static DateTimeOffset InFileOrder(DateTimeOffset now, int step) => now.AddTicks(10L * step);

    private async Task RefuseIfHistoryAsync(ImportFile file, CancellationToken cancellationToken)
    {
        var lastDay = file.LastDay;
        var income = await db.IncomeEntries.CountAsync(i => i.ReceivedOn <= lastDay, cancellationToken);
        var movements = await db.Movements.CountAsync(m => m.OccurredOn <= lastDay, cancellationToken);
        var months = await db.BudgetAllocations.Where(a => a.Month <= file.LastMonth).Select(a => a.Month).Distinct().CountAsync(cancellationToken);
        if (income + movements + months > 0)
        {
            throw new ConflictException(
                $"The app already has {income} income entries, {movements} movements and {months} months of saved shares dated on or " +
                $"before {lastDay:yyyy-MM-dd}: the import only fills a history that is empty up to there.");
        }
    }

    /// <summary>The file's tree, matched with the active one or added to it, every level placed by <see cref="TreeArrangement"/>.</summary>
    private async Task<ArrangedTree> ArrangeTreeAsync(ImportFile file, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var active = await db.Categories.Where(c => c.ArchivedAt == null).InFamilyOrder().ToListAsync(cancellationToken);
        var concepts = (await db.Concepts.Where(c => c.ArchivedAt == null).InFamilyOrder().ToListAsync(cancellationToken)).ToLookup(c => c.CategoryId);
        var rubros = (await db.Rubros.Where(r => r.ArchivedAt == null).InFamilyOrder().ToListAsync(cancellationToken)).ToLookup(r => r.ConceptId);
        var (matchedCategories, matchedConcepts, matchedRubros, wantedConcepts, wantedRubros) = (0, 0, 0, 0, 0);
        var changes = new List<OpeningBalanceChange>();
        var rubroIds = new Dictionary<(int, int, int), Guid>();

        var colors = active.Select(c => c.Color).ToList(); // a new category takes the first colour none has (#91)
        var categories = Place(
            [.. file.Categories.Select(c => c.Name)], active, c => c.Name, (c, order) => c.SortOrder = order,
            w =>
            {
                var color = CategoryColors.FirstFree(colors);
                colors.Add(color);
                return db.Categories.Add(new Category { Name = file.Categories[w].Name, OpeningBalance = file.Categories[w].OpeningBalance, Color = color, CreatedAt = now }).Entity;
            },
            ref matchedCategories);
        for (var c = 0; c < categories.Count; c++)
        {
            var (category, wanted) = (categories[c], file.Categories[c]);
            if (category.OpeningBalance != wanted.OpeningBalance)
            {
                changes.Add(new OpeningBalanceChange(category.Name, category.OpeningBalance, wanted.OpeningBalance));
                category.OpeningBalance = wanted.OpeningBalance;
            }

            wantedConcepts += wanted.Concepts.Count;
            var placedConcepts = Place(
                [.. wanted.Concepts.Select(k => k.Name)], [.. concepts[category.Id]], k => k.Name, (k, order) => k.SortOrder = order,
                w => db.Concepts.Add(new Concept { CategoryId = category.Id, Name = wanted.Concepts[w].Name, CreatedAt = now }).Entity,
                ref matchedConcepts);
            for (var k = 0; k < placedConcepts.Count; k++)
            {
                var (concept, wantedConcept) = (placedConcepts[k], wanted.Concepts[k]);
                wantedRubros += wantedConcept.Rubros.Count;
                var placedRubros = Place(
                    wantedConcept.Rubros, [.. rubros[concept.Id]], r => r.Name, (r, order) => r.SortOrder = order,
                    w => db.Rubros.Add(new Rubro { ConceptId = concept.Id, Name = wantedConcept.Rubros[w], CreatedAt = now }).Entity,
                    ref matchedRubros);
                for (var r = 0; r < placedRubros.Count; r++)
                {
                    rubroIds[(c, k, r)] = placedRubros[r].Id;
                }
            }
        }

        return new ArrangedTree(
            categories, rubroIds, new(categories.Count - matchedCategories, matchedCategories), new(wantedConcepts - matchedConcepts, matchedConcepts),
            new(wantedRubros - matchedRubros, matchedRubros), changes);
    }

    /// <summary>
    /// One parent's children placed (<see cref="TreeArrangement"/>): the file's, matched or created, and every one's
    /// position set. Returns the file's, in its order, and adds how many matched to <paramref name="matched"/>.
    /// </summary>
    private static List<T> Place<T>(
        IReadOnlyList<string> wanted, List<T> existing, Func<T, string> name, Action<T, int> place, Func<int, T> create, ref int matched)
    {
        var arrangement = TreeArrangement.Of(wanted, [.. existing.Select(name)]);
        for (var e = 0; e < existing.Count; e++)
        {
            place(existing[e], arrangement.ExistingPositions[e]);
        }

        var placed = new List<T>();
        for (var w = 0; w < wanted.Count; w++)
        {
            var item = arrangement.Matches[w] is { } m ? existing[m] : create(w);
            place(item, w);
            placed.Add(item);
        }

        matched += arrangement.Matched;
        return placed;
    }

    /// <summary>The tree as the file wants it: its categories (tracked), each rubro's id by its place in the file, the tallies and the balances changed.</summary>
    private sealed record ArrangedTree(
        IReadOnlyList<Category> Categories, IReadOnlyDictionary<(int, int, int), Guid> RubroIds, TreeTally CategoryTally, TreeTally ConceptTally,
        TreeTally RubroTally, IReadOnlyList<OpeningBalanceChange> Changes);
}
