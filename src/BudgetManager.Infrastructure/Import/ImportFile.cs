using BudgetManager.Contracts;
using BudgetManager.Contracts.Import;
using BudgetManager.Domain.Budgeting;
using BudgetManager.Domain.Categories;
using BudgetManager.Domain.Movements;
using BudgetManager.Domain.Refusals;

namespace BudgetManager.Infrastructure.Import;

/// <summary>A category from the file, checked: its name, opening balance and concepts, in the file's order.</summary>
internal sealed record CheckedCategory(string Name, decimal OpeningBalance, IReadOnlyList<CheckedConcept> Concepts);

/// <summary>A concept from the file, checked: its name and its rubros' names, in the file's order.</summary>
internal sealed record CheckedConcept(string Name, IReadOnlyList<string> Rubros);

/// <summary>An income entry from the file, checked; <see cref="EarnerField"/> is where its earner is, for a refusal about them.</summary>
internal sealed record CheckedIncome(string EarnerField, string? Earner, IncomeKind Kind, DateOnly ReceivedOn, decimal Amount);

/// <summary>A month's share for a category, which is its index in the file's categories.</summary>
internal sealed record CheckedAllocation(DateOnly Month, int Category, decimal Share);

/// <summary>A movement from the file, checked: its rubro as indexes into the file's tree.</summary>
internal sealed record CheckedMovement(int Category, int Concept, int Rubro, DateOnly OccurredOn, decimal Amount);

/// <summary>
/// The import file (#27, D30), checked before the database is touched: every field the shape needs is there, and every
/// value follows the app's own rules (names, amounts, shares, dates). The reader already checked the sheet, so this is
/// for a file edited by hand, or not the reader's: the first problem is refused, named by where it is in the file
/// (<c>movements[12].amount</c>).
/// <list type="bullet">
/// <item>Months are first days; every date falls inside the months imported, and the first month has its shares (the
/// budget starts there, D14, so the opening balances land in it).</item>
/// <item>Tree names compare as <see cref="TreeNames"/> does: two siblings may not share one, and movements and shares
/// name their place in the file's own tree.</item>
/// </list>
/// </summary>
internal sealed record ImportFile(
    DateOnly FirstMonth, DateOnly LastMonth, IReadOnlyList<CheckedCategory> Categories, IReadOnlyList<CheckedIncome> Income,
    IReadOnlyList<CheckedAllocation> Allocations, IReadOnlyList<CheckedMovement> Movements)
{
    private static readonly string FirstMonthField = Field(nameof(ImportRequest.FirstMonth));
    private static readonly string LastMonthField = Field(nameof(ImportRequest.LastMonth));
    private static readonly string CategoriesField = Field(nameof(ImportRequest.Categories));
    private static readonly string IncomeField = Field(nameof(ImportRequest.Income));
    private static readonly string AllocationsField = Field(nameof(ImportRequest.Allocations));
    private static readonly string MovementsField = Field(nameof(ImportRequest.Movements));
    private static readonly string NameField = Field(nameof(ImportCategoryRequest.Name));
    private static readonly string OpeningBalanceField = Field(nameof(ImportCategoryRequest.OpeningBalance));
    private static readonly string ConceptsField = Field(nameof(ImportCategoryRequest.Concepts));
    private static readonly string RubrosField = Field(nameof(ImportConceptRequest.Rubros));
    private static readonly string EarnerField = Field(nameof(ImportIncomeRequest.Earner));
    private static readonly string KindField = Field(nameof(ImportIncomeRequest.Kind));
    private static readonly string ReceivedOnField = Field(nameof(ImportIncomeRequest.ReceivedOn));
    private static readonly string AmountField = Field(nameof(ImportIncomeRequest.Amount));
    private static readonly string MonthField = Field(nameof(ImportAllocationRequest.Month));
    private static readonly string CategoryField = Field(nameof(ImportAllocationRequest.Category));
    private static readonly string ShareField = Field(nameof(ImportAllocationRequest.Share));
    private static readonly string ConceptField = Field(nameof(ImportMovementRequest.Concept));
    private static readonly string RubroField = Field(nameof(ImportMovementRequest.Rubro));
    private static readonly string OccurredOnField = Field(nameof(ImportMovementRequest.OccurredOn));

    /// <summary>The last day of the last month imported.</summary>
    public DateOnly LastDay => Span.LastDayOf(LastMonth);

    /// <summary>The request checked, or a refusal at the first field that breaks a rule.</summary>
    /// <param name="request">The file's contents.</param>
    /// <param name="today">Today, for the dates' window (<see cref="Dates"/>).</param>
    public static ImportFile Checked(ImportRequest request, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(request);
        var span = CheckedSpan(request, today);
        var categories = CheckedCategories(request.Categories);
        return new ImportFile(
            span.First, span.Last, categories,
            [.. Items(request.Income, IncomeField).Select(i => CheckedIncome(i.Item, i.Field, span))],
            CheckedAllocations(request.Allocations, span, categories),
            [.. Items(request.Movements, MovementsField).Select(m => CheckedMovement(m.Item, m.Field, span, categories))]);
    }

    /// <summary>The months imported: first days, in order, inside the dates' window (the last one before its end is reckoned).</summary>
    private static Span CheckedSpan(ImportRequest request, DateOnly today)
    {
        var first = Month(request.FirstMonth, FirstMonthField);
        var last = Month(request.LastMonth, LastMonthField);
        if (last < first)
        {
            throw new InvalidValueException(LastMonthField, "The last month can't come before the first.");
        }

        Dates.Valid(first, today, FirstMonthField);
        Dates.Valid(last, today, LastMonthField);
        Dates.Valid(Span.LastDayOf(last), today, LastMonthField);
        return new Span(first, last);
    }

    private static List<CheckedCategory> CheckedCategories(IReadOnlyList<ImportCategoryRequest?>? requested)
    {
        var items = Items(requested, CategoriesField);
        if (items.Count == 0)
        {
            throw new InvalidValueException(CategoriesField, "List at least one category.");
        }

        var names = Siblings("category");
        return
        [
            .. items.Select(c => new CheckedCategory(
                names(c.Item.Name, $"{c.Field}.{NameField}"),
                Amounts.Valid(Required(c.Item.OpeningBalance, $"{c.Field}.{OpeningBalanceField}"), $"{c.Field}.{OpeningBalanceField}"),
                CheckedConcepts(c.Item.Concepts, $"{c.Field}.{ConceptsField}"))),
        ];
    }

    private static List<CheckedConcept> CheckedConcepts(IReadOnlyList<ImportConceptRequest?>? requested, string field)
    {
        var names = Siblings("concept");
        return
        [
            .. Items(requested, field).Select(k =>
            {
                var name = names(k.Item.Name, $"{k.Field}.{NameField}");
                var rubros = Siblings("rubro");
                return new CheckedConcept(name, [.. Items(k.Item.Rubros, $"{k.Field}.{RubrosField}").Select(r => rubros(r.Item, r.Field))]);
            }),
        ];
    }

    private static CheckedIncome CheckedIncome(ImportIncomeRequest income, string field, Span span)
    {
        var earnerField = $"{field}.{EarnerField}";
        var earner = income.Earner is null ? null : Names.Valid(income.Earner, earnerField, "member name");
        var kind = Required(income.Kind, $"{field}.{KindField}");
        if (!Enum.IsDefined(kind))
        {
            throw new InvalidValueException($"{field}.{KindField}", "Not an income kind.");
        }

        return new CheckedIncome(
            earnerField, earner, kind, span.Inside(income.ReceivedOn, $"{field}.{ReceivedOnField}"),
            IncomeAmounts.Valid(Required(income.Amount, $"{field}.{AmountField}"), $"{field}.{AmountField}"));
    }

    private static List<CheckedAllocation> CheckedAllocations(
        IReadOnlyList<ImportAllocationRequest?>? requested, Span span, IReadOnlyList<CheckedCategory> categories)
    {
        var seen = new HashSet<(DateOnly, int)>();
        var allocations = new List<CheckedAllocation>();
        foreach (var (allocation, field) in Items(requested, AllocationsField))
        {
            var month = Month(allocation.Month, $"{field}.{MonthField}");
            if (month < span.First || month > span.Last)
            {
                throw span.Outside($"{field}.{MonthField}");
            }

            var category = CategoryIndex(categories, allocation.Category, $"{field}.{CategoryField}");
            var share = AllocationShares.Valid(Required(allocation.Share, $"{field}.{ShareField}"), $"{field}.{ShareField}");
            if (!seen.Add((month, category)))
            {
                throw new InvalidValueException(field, $"Its category's share for {month:yyyy-MM} is listed twice.");
            }

            allocations.Add(new CheckedAllocation(month, category, share));
        }

        if (!allocations.Exists(a => a.Month == span.First))
        {
            throw new InvalidValueException(AllocationsField, $"The first month ({span.First:yyyy-MM}) needs its shares: the budget starts there.");
        }

        return allocations;
    }

    private static CheckedMovement CheckedMovement(ImportMovementRequest movement, string field, Span span, List<CheckedCategory> categories)
    {
        var category = CategoryIndex(categories, movement.Category, $"{field}.{CategoryField}");
        var concepts = categories[category].Concepts;
        var concept = Index(concepts.Select(k => k.Name), movement.Concept, $"{field}.{ConceptField}", "concept", "its category");
        var rubro = Index(concepts[concept].Rubros, movement.Rubro, $"{field}.{RubroField}", "rubro", "its concept");
        return new CheckedMovement(
            category, concept, rubro, span.Inside(movement.OccurredOn, $"{field}.{OccurredOnField}"),
            MovementAmounts.Valid(Required(movement.Amount, $"{field}.{AmountField}"), $"{field}.{AmountField}"));
    }

    private static int CategoryIndex(IReadOnlyList<CheckedCategory> categories, string? name, string field) =>
        Index(categories.Select(c => c.Name), name, field, "category", "the file");

    /// <summary>Where <paramref name="name"/> is among <paramref name="names"/>, or a refusal at the field.</summary>
    private static int Index(IEnumerable<string> names, string? name, string field, string what, string where)
    {
        var wanted = Names.Valid(name, field, $"{what} name");
        var index = names.ToList().FindIndex(n => TreeNames.Comparer.Equals(n, wanted));
        return index >= 0 ? index : throw new InvalidValueException(field, $"There's no {what} named '{wanted}' in {where}.");
    }

    /// <summary>A month: its first day, or a refusal at the field.</summary>
    private static DateOnly Month(DateOnly? month, string field)
    {
        var value = Required(month, field);
        return value.Day == 1 ? value : throw new InvalidValueException(field, "A month is written as its first day (2026-01-01).");
    }

    /// <summary>
    /// A checker for one parent's children: each name follows the name rule and isn't taken by an earlier sibling
    /// (<see cref="TreeNames"/>).
    /// </summary>
    private static Func<string?, string, string> Siblings(string what)
    {
        var seen = new HashSet<string>(TreeNames.Comparer);
        return (name, field) =>
        {
            var valid = Names.Valid(name, field, $"{what} name");
            return seen.Add(valid)
                ? valid
                : throw new InvalidValueException(field, $"Another {what} here is named '{valid}' (upper and lower case count as the same).");
        };
    }

    /// <summary>A list's items, each with its place in the file; a missing list or item is refused there.</summary>
    private static List<(T Item, string Field)> Items<T>(IReadOnlyList<T?>? items, string field)
        where T : class =>
        [.. Required(items, field).Select((item, i) => (Required(item, $"{field}[{i}]"), $"{field}[{i}]"))];

    private static T Required<T>(T? value, string field)
        where T : class =>
        value ?? throw Missing(field);

    private static T Required<T>(T? value, string field)
        where T : struct =>
        value ?? throw Missing(field);

    private static InvalidValueException Missing(string field) => new(field, "Missing.");

    private static string Field(string property) => ContractJson.FieldName(property);

    /// <summary>The months imported, from the first's first day to the last's last day.</summary>
    private sealed record Span(DateOnly First, DateOnly Last)
    {
        public static DateOnly LastDayOf(DateOnly month) => month.AddMonths(1).AddDays(-1);

        /// <summary>A date inside the months imported, or a refusal at the field.</summary>
        public DateOnly Inside(DateOnly? date, string field)
        {
            var value = Required(date, field);
            return value >= First && value <= LastDayOf(Last) ? value : throw Outside(field);
        }

        public InvalidValueException Outside(string field) => new(field, $"Outside the months imported ({First:yyyy-MM} to {Last:yyyy-MM}).");
    }
}
