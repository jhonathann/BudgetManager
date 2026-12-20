using BudgetManager.Contracts;
using BudgetManager.Contracts.Import;
using BudgetManager.Domain.Budgeting;
using BudgetManager.Domain.Movements;
using BudgetManager.Domain.Refusals;

namespace BudgetManager.Infrastructure.Import;

/// <summary>A category from the file, checked: its name, opening balance and concepts, in the file's order.</summary>
internal sealed record CheckedCategory(string Name, decimal OpeningBalance, IReadOnlyList<CheckedConcept> Concepts);

/// <summary>A concept from the file, checked: its name and its rubros' names, in the file's order.</summary>
internal sealed record CheckedConcept(string Name, IReadOnlyList<string> Rubros);

/// <summary>An income entry from the file, checked; <see cref="Field"/> is where it is, for a refusal about its earner.</summary>
internal sealed record CheckedIncome(string Field, string? Earner, IncomeKind Kind, DateOnly ReceivedOn, decimal Amount);

/// <summary>A month's share for a category, which is its index in the file's categories.</summary>
internal sealed record CheckedShare(DateOnly Month, int Category, decimal Share);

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
/// <item>Tree names compare as the database does (upper and lower case equal, accents count): two siblings may not
/// share one, and movements and shares name their place in the file's own tree.</item>
/// </list>
/// </summary>
internal sealed record ImportFile(
    DateOnly FirstMonth, DateOnly LastMonth, IReadOnlyList<CheckedCategory> Categories, IReadOnlyList<CheckedIncome> Income,
    IReadOnlyList<CheckedShare> Shares, IReadOnlyList<CheckedMovement> Movements)
{
    /// <summary>How the database's case-insensitive collation compares names (<c>case_insensitive</c>): accents count.</summary>
    public static readonly StringComparer NameComparer = StringComparer.InvariantCultureIgnoreCase;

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
    public DateOnly LastDay => LastMonth.AddMonths(1).AddDays(-1);

    /// <summary>The request checked, or a refusal at the first field that breaks a rule.</summary>
    /// <param name="request">The file's contents.</param>
    /// <param name="today">Today, for the dates' window (<see cref="Dates"/>).</param>
    public static ImportFile Checked(ImportRequest request, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(request);
        var first = Month(request.FirstMonth, FirstMonthField);
        var last = Month(request.LastMonth, LastMonthField);
        if (last < first)
        {
            throw new InvalidValueException(LastMonthField, "The last month can't come before the first.");
        }

        Dates.Valid(first, today, FirstMonthField);
        var file = new ImportFile(first, last, [], [], [], []);
        Dates.Valid(file.LastDay, today, LastMonthField);

        var categories = CheckedCategories(request.Categories);
        file = file with { Categories = categories };
        return file with
        {
            Income = [.. Items(request.Income, IncomeField).Select(i => file.CheckedIncome(i.Item, i.Field))],
            Shares = file.CheckedShares(request.Allocations),
            Movements = [.. Items(request.Movements, MovementsField).Select(m => file.CheckedMovement(m.Item, m.Field))],
        };
    }

    private static IReadOnlyList<CheckedCategory> CheckedCategories(IReadOnlyList<ImportCategoryRequest?>? requested)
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

    private static IReadOnlyList<CheckedConcept> CheckedConcepts(IReadOnlyList<ImportConceptRequest?>? requested, string field)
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

    private CheckedIncome CheckedIncome(ImportIncomeRequest income, string field)
    {
        var earner = income.Earner is null ? null : Names.Valid(income.Earner, $"{field}.{EarnerField}", "member name");
        var kind = Required(income.Kind, $"{field}.{KindField}");
        if (!Enum.IsDefined(kind))
        {
            throw new InvalidValueException($"{field}.{KindField}", "Not an income kind.");
        }

        return new CheckedIncome(
            field, earner, kind, Inside(income.ReceivedOn, $"{field}.{ReceivedOnField}"),
            IncomeAmounts.Valid(Required(income.Amount, $"{field}.{AmountField}"), $"{field}.{AmountField}"));
    }

    private List<CheckedShare> CheckedShares(IReadOnlyList<ImportAllocationRequest?>? requested)
    {
        var seen = new HashSet<(DateOnly, int)>();
        var shares = new List<CheckedShare>();
        foreach (var (share, field) in Items(requested, AllocationsField))
        {
            var month = Month(share.Month, $"{field}.{MonthField}");
            if (month < FirstMonth || month > LastMonth)
            {
                throw Outside($"{field}.{MonthField}");
            }

            var category = CategoryIndex(share.Category, $"{field}.{CategoryField}");
            var value = AllocationShares.Valid(Required(share.Share, $"{field}.{ShareField}"), $"{field}.{ShareField}");
            if (!seen.Add((month, category)))
            {
                throw new InvalidValueException(field, $"Its category's share for {month:yyyy-MM} is listed twice.");
            }

            shares.Add(new CheckedShare(month, category, value));
        }

        if (!shares.Exists(s => s.Month == FirstMonth))
        {
            throw new InvalidValueException(AllocationsField, $"The first month ({FirstMonth:yyyy-MM}) needs its shares: the budget starts there.");
        }

        return shares;
    }

    private CheckedMovement CheckedMovement(ImportMovementRequest movement, string field)
    {
        var category = CategoryIndex(movement.Category, $"{field}.{CategoryField}");
        var concept = Index(Categories[category].Concepts.Select(k => k.Name), movement.Concept, $"{field}.{ConceptField}", "concept", "its category");
        var rubro = Index(Categories[category].Concepts[concept].Rubros, movement.Rubro, $"{field}.{RubroField}", "rubro", "its concept");
        return new CheckedMovement(
            category, concept, rubro, Inside(movement.OccurredOn, $"{field}.{OccurredOnField}"),
            MovementAmounts.Valid(Required(movement.Amount, $"{field}.{AmountField}"), $"{field}.{AmountField}"));
    }

    private int CategoryIndex(string? name, string field) =>
        Index(Categories.Select(c => c.Name), name, field, "category", "the file");

    /// <summary>Where <paramref name="name"/> is among <paramref name="names"/>, or a refusal at the field.</summary>
    private static int Index(IEnumerable<string> names, string? name, string field, string what, string where)
    {
        var wanted = Names.Valid(name, field, $"{what} name");
        var index = names.ToList().FindIndex(n => NameComparer.Equals(n, wanted));
        return index >= 0 ? index : throw new InvalidValueException(field, $"There's no {what} named '{wanted}' in {where}.");
    }

    /// <summary>A date inside the months imported, or a refusal at the field.</summary>
    private DateOnly Inside(DateOnly? date, string field)
    {
        var value = Required(date, field);
        return value >= FirstMonth && value <= LastDay ? value : throw Outside(field);
    }

    private InvalidValueException Outside(string field) =>
        new(field, $"Outside the months imported ({FirstMonth:yyyy-MM} to {LastMonth:yyyy-MM}).");

    /// <summary>A month: its first day, or a refusal at the field.</summary>
    private static DateOnly Month(DateOnly? month, string field)
    {
        var value = Required(month, field);
        return value.Day == 1 ? value : throw new InvalidValueException(field, "A month is written as its first day (2026-01-01).");
    }

    /// <summary>
    /// A checker for one parent's children: each name follows the name rule and isn't taken by an earlier sibling
    /// (as the database compares them).
    /// </summary>
    private static Func<string?, string, string> Siblings(string what)
    {
        var seen = new HashSet<string>(NameComparer);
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
}
