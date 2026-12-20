using BudgetManager.Contracts.Import;
using BudgetManager.Domain.Budgeting;
using BudgetManager.Domain.Categories;
using BudgetManager.Domain.Movements;
using BudgetManager.Domain.Refusals;
using BudgetManager.Infrastructure.Categories;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BudgetManager.Infrastructure.Import;

/// <summary>How many of one level of the tree the import created, and how many it found already there.</summary>
public sealed record TreeTally(int Created, int Matched);

/// <summary>A category that was already there and whose opening balance the import changed.</summary>
public sealed record OpeningBalanceChange(string Category, decimal Before, decimal After);

/// <summary>What an import saved, or would have saved (a dry run, <see cref="Saved"/> false).</summary>
public sealed record ImportSummary(
    DateOnly FirstMonth, DateOnly LastMonth, string LoggedBy, TreeTally Categories, TreeTally Concepts, TreeTally Rubros,
    IReadOnlyList<OpeningBalanceChange> OpeningBalances, int IncomeEntries, decimal IncomeTotal, int Shares, int Movements,
    decimal MovementsTotal, bool Saved);

/// <summary>
/// The spreadsheet history's import (#27, D30): the file the local reader wrote, applied by the admin tool in one
/// transaction, so it all goes in or nothing does.
/// <list type="bullet">
/// <item>The file is checked first (<see cref="ImportFile"/>), then against the database: every earner, and the member
/// it's logged by, is an active member, and nothing is dated on or before the last month imported yet (no income,
/// movement or saved shares: shares saved earlier would move the budget's start, and the opening balances with it).
/// Anything from the following months stays as it is.</item>
/// <item>The tree is matched by name with the active items (as the database compares names): a category already there
/// takes the file's opening balance. The file's items take its order; any other active item keeps its own order, after
/// them. Nothing is renamed or archived.</item>
/// <item>Income and movements are logged by the member named, now; movements are marked as imported
/// (<see cref="MovementSource.Import"/>).</item>
/// <item>While it runs, nothing else can write to the tree, the budget, income or movements, nor change a member (the
/// tables are locked, reads go on), so its check still holds when it saves. A dry run does everything, then rolls
/// back.</item>
/// </list>
/// </summary>
public sealed class HistoryImport(BudgetDbContext db, TimeProvider time)
{
    /// <summary>Where a refusal about the member it's logged by points: the admin tool's option.</summary>
    public const string LoggedByField = "--by";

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
            // Members first, then the rest, always in this order.
            await db.Database.ExecuteSqlAsync($"LOCK TABLE members IN SHARE MODE", cancellationToken);
            await db.Database.ExecuteSqlAsync(
                $"LOCK TABLE categories, concepts, rubros, budget_allocations, income_entries, movements IN SHARE ROW EXCLUSIVE MODE",
                cancellationToken);

            var by = await ActiveMemberAsync(byName, cancellationToken)
                ?? throw new InvalidValueException(LoggedByField, $"No active member is named '{byName}'.");
            var earners = await EarnersAsync(file, cancellationToken);
            await RefuseIfHistoryAsync(file, cancellationToken);

            var (categories, rubroIds, tallies, changes) = await ArrangeTreeAsync(file, now, cancellationToken);
            db.BudgetAllocations.AddRange(file.Shares.Select(s => new BudgetAllocation { Month = s.Month, CategoryId = categories[s.Category].Id, Share = s.Share }));
            db.IncomeEntries.AddRange(file.Income.Select(i => new IncomeEntry
            {
                Id = Guid.CreateVersion7(),
                MemberId = i.Earner is null ? null : earners[i.Earner],
                Kind = i.Kind,
                ReceivedOn = i.ReceivedOn,
                Amount = i.Amount,
                CreatedBy = by.Id,
                CreatedAt = now,
            }));
            db.Movements.AddRange(file.Movements.Select(m => new Movement
            {
                Id = Guid.CreateVersion7(),
                RubroId = rubroIds[(m.Category, m.Concept, m.Rubro)],
                OccurredOn = m.OccurredOn,
                Amount = m.Amount,
                Source = MovementSource.Import,
                CreatedBy = by.Id,
                CreatedAt = now,
            }));
            await db.SaveChangesAsync(cancellationToken);

            if (!dryRun)
            {
                await transaction.CommitAsync(cancellationToken);
            }

            return new ImportSummary(
                file.FirstMonth, file.LastMonth, by.DisplayName, tallies[0], tallies[1], tallies[2], changes,
                file.Income.Count, file.Income.Sum(i => i.Amount), file.Shares.Count, file.Movements.Count, file.Movements.Sum(m => m.Amount),
                Saved: !dryRun);
        }
        finally
        {
            db.ChangeTracker.Clear(); // nothing tracked outlives the call; a dry run's transaction rolls back when disposed
        }
    }

    private Task<Domain.Members.Member?> ActiveMemberAsync(string name, CancellationToken cancellationToken) =>
        db.Members.AsNoTracking().SingleOrDefaultAsync(m => m.DisplayName == name && m.DeactivatedAt == null, cancellationToken);

    /// <summary>Each earner's member id, by the name in the file; one that isn't an active member is refused where it first appears.</summary>
    private async Task<Dictionary<string, Guid>> EarnersAsync(ImportFile file, CancellationToken cancellationToken)
    {
        var earners = new Dictionary<string, Guid>(StringComparer.Ordinal);
        foreach (var income in file.Income.Where(i => i.Earner is not null))
        {
            var name = income.Earner!;
            if (!earners.ContainsKey(name))
            {
                earners[name] = (await ActiveMemberAsync(name, cancellationToken))?.Id
                    ?? throw new InvalidValueException($"{income.Field}.earner", $"No active member is named '{name}'.");
            }
        }

        return earners;
    }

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
                $"before {lastDay:yyyy-MM-dd}: the import only fills a history that is empty up to there. Nothing was imported.");
        }
    }

    /// <summary>
    /// The file's tree, matched with the active one or added to it, in the file's order; returns the categories in the
    /// file's order (tracked), each rubro's id by its place in the file, the tallies and the balances changed.
    /// </summary>
    private async Task<(IReadOnlyList<Category> Categories, Dictionary<(int, int, int), Guid> RubroIds, TreeTally[] Tallies, IReadOnlyList<OpeningBalanceChange> Changes)> ArrangeTreeAsync(
        ImportFile file, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var active = await db.Categories.Where(c => c.ArchivedAt == null).InFamilyOrder()
            .Include(c => c.Concepts.Where(k => k.ArchivedAt == null).OrderBy(k => k.SortOrder).ThenBy(k => k.Name).ThenBy(k => k.Id))
            .ThenInclude(k => k.Rubros.Where(r => r.ArchivedAt == null).OrderBy(r => r.SortOrder).ThenBy(r => r.Name).ThenBy(r => r.Id))
            .AsSplitQuery()
            .ToListAsync(cancellationToken);
        var (categories, concepts, rubros) = (new Tally(), new Tally(), new Tally());
        var changes = new List<OpeningBalanceChange>();
        var rubroIds = new Dictionary<(int, int, int), Guid>();

        var arranged = Arrange(file.Categories, active, c => c.Name, c => c.Name, c =>
        {
            var category = new Category { Name = c.Name, OpeningBalance = c.OpeningBalance, CreatedAt = now };
            db.Categories.Add(category);
            return category;
        }, (c, order) => c.SortOrder = order, categories);

        foreach (var (category, wanted, c) in arranged.Zip(file.Categories, Enumerable.Range(0, arranged.Count)))
        {
            if (category.OpeningBalance != wanted.OpeningBalance)
            {
                changes.Add(new OpeningBalanceChange(category.Name, category.OpeningBalance, wanted.OpeningBalance));
                category.OpeningBalance = wanted.OpeningBalance;
            }

            var keptConcepts = category.Concepts.ToList();
            var arrangedConcepts = Arrange(wanted.Concepts, keptConcepts, k => k.Name, k => k.Name, k =>
            {
                var concept = new Concept { Name = k.Name, CreatedAt = now };
                category.Concepts.Add(concept);
                return concept;
            }, (k, order) => k.SortOrder = order, concepts);

            foreach (var (concept, wantedConcept, k) in arrangedConcepts.Zip(wanted.Concepts, Enumerable.Range(0, arrangedConcepts.Count)))
            {
                var arrangedRubros = Arrange(wantedConcept.Rubros, concept.Rubros.ToList(), r => r, r => r.Name, r =>
                {
                    var rubro = new Rubro { Name = r, CreatedAt = now };
                    concept.Rubros.Add(rubro);
                    return rubro;
                }, (r, order) => r.SortOrder = order, rubros);
                foreach (var (rubro, r) in arrangedRubros.Select((rubro, r) => (rubro, r)))
                {
                    rubroIds[(c, k, r)] = rubro.Id;
                }
            }
        }

        return (arranged, rubroIds, [categories.Result, concepts.Result, rubros.Result], changes);
    }

    /// <summary>
    /// One parent's children: each of the file's, in its order, matched by name with an existing one or created; then
    /// the other existing ones, in their order. Every one's position becomes its place in that list. Returns the file's,
    /// in its order.
    /// </summary>
    private static List<T> Arrange<TWanted, T>(
        IEnumerable<TWanted> wanted, IReadOnlyList<T> existing, Func<TWanted, string> wantedName, Func<T, string> name,
        Func<TWanted, T> create, Action<T, int> place, Tally tally)
        where T : class
    {
        var matched = new List<T>();
        foreach (var item in wanted)
        {
            var found = existing.FirstOrDefault(e => ImportFile.NameComparer.Equals(name(e), wantedName(item)));
            tally.Count(found is not null);
            matched.Add(found ?? create(item));
        }

        var order = 0;
        foreach (var item in matched.Concat(existing.Except(matched)))
        {
            place(item, order++);
        }

        return matched;
    }

    private sealed class Tally
    {
        private int _created;
        private int _matched;

        public TreeTally Result => new(_created, _matched);

        public void Count(bool matched)
        {
            if (matched)
            {
                _matched++;
            }
            else
            {
                _created++;
            }
        }
    }
}
