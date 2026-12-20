using BudgetManager.Contracts.Import;
using BudgetManager.Domain.Budgeting;
using BudgetManager.Domain.Refusals;
using BudgetManager.Infrastructure.Import;

namespace BudgetManager.Infrastructure.Tests.Import;

/// <summary>The import file's checks (#27, D30), before the database is touched. Names and amounts are made up (D12).</summary>
public class ImportFileTests
{
    private static readonly DateOnly Today = new(2026, 12, 19);

    [Fact]
    public void A_valid_file_is_read_with_its_rubros_found_by_name_as_the_database_compares_them()
    {
        var file = ImportFile.Checked(ImportSamples.Valid() with
        {
            Categories = Set(ImportSamples.Valid().Categories, 0, ImportSamples.Valid().Categories![0] with { Name = "  Hogar " }),
        }, Today);

        Assert.Equal((new DateOnly(2026, 1, 1), new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 28)), (file.FirstMonth, file.LastMonth, file.LastDay));
        Assert.Equal(["Hogar", "Ahorros"], file.Categories.Select(c => c.Name));
        Assert.Equal((150_000.5m, 0m), (file.Categories[0].OpeningBalance, file.Categories[1].OpeningBalance));
        Assert.Equal(["Mercado", "Frutas"], file.Categories[0].Concepts[0].Rubros);
        Assert.Empty(file.Categories[1].Concepts[1].Rubros); // an empty concept is kept
        Assert.Equal(
            [new CheckedIncome("income[0].earner", "Ana", IncomeKind.Salary, new(2026, 1, 1), 3_000_000m), new CheckedIncome("income[1].earner", "Luis", IncomeKind.Salary, new(2026, 2, 1), 2_000_000m),
             new CheckedIncome("income[2].earner", null, IncomeKind.Other, new(2026, 2, 1), 100_000m), new CheckedIncome("income[3].earner", "Ana", IncomeKind.Bonus, new(2026, 2, 1), 400_000m)],
            file.Income);
        Assert.Equal([new CheckedAllocation(new(2026, 1, 1), 0, 0.8m), new CheckedAllocation(new(2026, 1, 1), 1, 0.2m), new CheckedAllocation(new(2026, 2, 1), 0, 0.75m), new CheckedAllocation(new(2026, 2, 1), 1, 0.25m)], file.Allocations);
        Assert.Equal(
            [new CheckedMovement(0, 0, 0, new(2026, 1, 5), 85_000m), new CheckedMovement(0, 0, 1, new(2026, 2, 28), 12_500.5m), new CheckedMovement(0, 1, 0, new(2026, 1, 31), -1_000m),
             new CheckedMovement(1, 0, 0, new(2026, 1, 1), 50m)],
            file.Movements);
    }

    [Theory]
    [InlineData("first month missing", "firstMonth", "Missing.")]
    [InlineData("last month missing", "lastMonth", "Missing.")]
    [InlineData("last month not a first day", "lastMonth", "A month is written as its first day (2026-01-01).")]
    [InlineData("last month before the first", "lastMonth", "The last month can't come before the first.")]
    [InlineData("first month before 2000", "firstMonth", "A date from 2000-01-01 to a year after today (2027-12-19).")]
    [InlineData("last month ends past a year from today", "lastMonth", "A date from 2000-01-01 to a year after today (2027-12-19).")]
    [InlineData("last month at the end of the calendar", "lastMonth", "A date from 2000-01-01 to a year after today (2027-12-19).")]
    [InlineData("categories missing", "categories", "Missing.")]
    [InlineData("no categories", "categories", "List at least one category.")]
    [InlineData("a category missing", "categories[1]", "Missing.")]
    [InlineData("a category name with a line break", "categories[0].name", "A category name needs 1 to 100 characters, none of them hidden (control or zero-width characters).")]
    [InlineData("two categories with one name", "categories[1].name", "Another category here is named 'HOGAR' (upper and lower case count as the same).")]
    [InlineData("an opening balance missing", "categories[0].openingBalance", "Missing.")]
    [InlineData("an opening balance past the cent", "categories[0].openingBalance", "An amount has at most 2 decimals and 12 digits before them.")]
    [InlineData("concepts missing", "categories[0].concepts", "Missing.")]
    [InlineData("a concept missing", "categories[0].concepts[1]", "Missing.")]
    [InlineData("two concepts with one name", "categories[0].concepts[1].name", "Another concept here is named 'comida' (upper and lower case count as the same).")]
    [InlineData("rubros missing", "categories[0].concepts[0].rubros", "Missing.")]
    [InlineData("a rubro missing", "categories[0].concepts[0].rubros[1]", "Missing.")]
    [InlineData("two rubros with one name", "categories[0].concepts[0].rubros[1]", "Another rubro here is named 'MERCADO' (upper and lower case count as the same).")]
    [InlineData("income missing", "income", "Missing.")]
    [InlineData("an income entry missing", "income[0]", "Missing.")]
    [InlineData("an earner with a hidden character", "income[0].earner", "A member name needs 1 to 100 characters, none of them hidden (control or zero-width characters).")]
    [InlineData("an income kind missing", "income[0].kind", "Missing.")]
    [InlineData("an income kind that isn't one", "income[0].kind", "Not an income kind.")]
    [InlineData("an income day missing", "income[0].receivedOn", "Missing.")]
    [InlineData("income before the first month", "income[0].receivedOn", "Outside the months imported (2026-01 to 2026-02).")]
    [InlineData("income after the last month", "income[0].receivedOn", "Outside the months imported (2026-01 to 2026-02).")]
    [InlineData("an income amount missing", "income[0].amount", "Missing.")]
    [InlineData("an income of zero", "income[0].amount", "An income is more than 0.")]
    [InlineData("allocations missing", "allocations", "Missing.")]
    [InlineData("a share missing", "allocations[0]", "Missing.")]
    [InlineData("a share's month missing", "allocations[0].month", "Missing.")]
    [InlineData("a share's month not a first day", "allocations[0].month", "A month is written as its first day (2026-01-01).")]
    [InlineData("a share before the first month", "allocations[0].month", "Outside the months imported (2026-01 to 2026-02).")]
    [InlineData("a share after the last month", "allocations[0].month", "Outside the months imported (2026-01 to 2026-02).")]
    [InlineData("a share's category missing", "allocations[0].category", "A category name needs 1 to 100 characters, none of them hidden (control or zero-width characters).")]
    [InlineData("a share for a category not in the file", "allocations[0].category", "There's no category named 'Viajes' in the file.")]
    [InlineData("a share's value missing", "allocations[0].share", "Missing.")]
    [InlineData("a share over the whole", "allocations[0].share", "A share is from 0 to 1 (0% to 100%), with at most 4 decimals (2 in the percentage).")]
    [InlineData("a category's share listed twice in a month", "allocations[1]", "Its category's share for 2026-01 is listed twice.")]
    [InlineData("no shares for the first month", "allocations", "The first month (2026-01) needs its shares: the budget starts there.")]
    [InlineData("movements missing", "movements", "Missing.")]
    [InlineData("a movement missing", "movements[0]", "Missing.")]
    [InlineData("a movement in a category not in the file", "movements[0].category", "There's no category named 'Viajes' in the file.")]
    [InlineData("a movement in a concept not in its category", "movements[0].concept", "There's no concept named 'Fondo' in its category.")]
    [InlineData("a movement in a rubro not in its concept", "movements[0].rubro", "There's no rubro named 'Arriendo' in its concept.")]
    [InlineData("a movement's day missing", "movements[0].occurredOn", "Missing.")]
    [InlineData("a movement after the last month", "movements[0].occurredOn", "Outside the months imported (2026-01 to 2026-02).")]
    [InlineData("a movement amount missing", "movements[0].amount", "Missing.")]
    [InlineData("a movement of zero", "movements[0].amount", "A movement isn't 0: positive for a purchase, negative for a refund.")]
    public void A_file_that_breaks_a_rule_is_refused_at_the_first_field_that_does(string breaks, string field, string message)
    {
        var refusal = Assert.Throws<InvalidValueException>(() => ImportFile.Checked(Broken(breaks), Today));

        Assert.Equal((field, message), (refusal.Field, refusal.Message));
    }

    [Fact]
    public void A_file_is_required() =>
        Assert.Throws<ArgumentNullException>(() => ImportFile.Checked(null!, Today));

    private static ImportRequest Broken(string breaks)
    {
        var valid = ImportSamples.Valid();
        var hogar = valid.Categories![0];
        var comida = hogar.Concepts![0];
        var income = valid.Income![0];
        var share = valid.Allocations![0];
        var movement = valid.Movements![0];
        return breaks switch
        {
            "first month missing" => valid with { FirstMonth = null },
            "last month missing" => valid with { LastMonth = null },
            "last month not a first day" => valid with { LastMonth = new DateOnly(2026, 2, 15) },
            "last month before the first" => valid with { LastMonth = new DateOnly(2025, 12, 1) },
            "first month before 2000" => valid with { FirstMonth = new DateOnly(1999, 12, 1) },
            "last month ends past a year from today" => valid with { LastMonth = new DateOnly(2027, 12, 1) },
            "last month at the end of the calendar" => valid with { LastMonth = new DateOnly(9999, 12, 1) },
            "categories missing" => valid with { Categories = null },
            "no categories" => valid with { Categories = [] },
            "a category missing" => valid with { Categories = Set(valid.Categories, 1, null) },
            "a category name with a line break" => WithHogar(hogar with { Name = "Ho\ngar" }),
            "two categories with one name" => valid with { Categories = Set(valid.Categories, 1, valid.Categories[1] with { Name = "HOGAR" }) },
            "an opening balance missing" => WithHogar(hogar with { OpeningBalance = null }),
            "an opening balance past the cent" => WithHogar(hogar with { OpeningBalance = 0.001m }),
            "concepts missing" => WithHogar(hogar with { Concepts = null }),
            "a concept missing" => WithHogar(hogar with { Concepts = Set(hogar.Concepts, 1, null) }),
            "two concepts with one name" => WithHogar(hogar with { Concepts = Set(hogar.Concepts, 1, hogar.Concepts[1] with { Name = "comida" }) }),
            "rubros missing" => WithComida(comida with { Rubros = null }),
            "a rubro missing" => WithComida(comida with { Rubros = Set(comida.Rubros, 1, null) }),
            "two rubros with one name" => WithComida(comida with { Rubros = Set(comida.Rubros, 1, "MERCADO") }),
            "income missing" => valid with { Income = null },
            "an income entry missing" => valid with { Income = Set(valid.Income, 0, null) },
            "an earner with a hidden character" => WithIncome(income with { Earner = "An\u200Ba" }),
            "an income kind missing" => WithIncome(income with { Kind = null }),
            "an income kind that isn't one" => WithIncome(income with { Kind = (IncomeKind)9 }),
            "an income day missing" => WithIncome(income with { ReceivedOn = null }),
            "income before the first month" => WithIncome(income with { ReceivedOn = new DateOnly(2025, 12, 31) }),
            "income after the last month" => WithIncome(income with { ReceivedOn = new DateOnly(2026, 3, 1) }),
            "an income amount missing" => WithIncome(income with { Amount = null }),
            "an income of zero" => WithIncome(income with { Amount = 0m }),
            "allocations missing" => valid with { Allocations = null },
            "a share missing" => WithShare(null),
            "a share's month missing" => WithShare(share with { Month = null }),
            "a share's month not a first day" => WithShare(share with { Month = new DateOnly(2026, 1, 2) }),
            "a share before the first month" => WithShare(share with { Month = new DateOnly(2025, 12, 1) }),
            "a share after the last month" => WithShare(share with { Month = new DateOnly(2026, 3, 1) }),
            "a share's category missing" => WithShare(share with { Category = null }),
            "a share for a category not in the file" => WithShare(share with { Category = "Viajes" }),
            "a share's value missing" => WithShare(share with { Share = null }),
            "a share over the whole" => WithShare(share with { Share = 1.0001m }),
            "a category's share listed twice in a month" => valid with { Allocations = Set(valid.Allocations, 1, share with { Category = "hogar", Share = 0.1m }) },
            "no shares for the first month" => valid with { Allocations = [.. valid.Allocations.Where(a => a!.Month != new DateOnly(2026, 1, 1))] },
            "movements missing" => valid with { Movements = null },
            "a movement missing" => WithMovement(null),
            "a movement in a category not in the file" => WithMovement(movement with { Category = "Viajes" }),
            "a movement in a concept not in its category" => WithMovement(movement with { Concept = "Fondo" }),
            "a movement in a rubro not in its concept" => WithMovement(movement with { Rubro = "Arriendo" }),
            "a movement's day missing" => WithMovement(movement with { OccurredOn = null }),
            "a movement after the last month" => WithMovement(movement with { OccurredOn = new DateOnly(2026, 3, 1) }),
            "a movement amount missing" => WithMovement(movement with { Amount = null }),
            "a movement of zero" => WithMovement(movement with { Amount = 0m }),
            _ => throw new ArgumentOutOfRangeException(nameof(breaks), breaks, null),
        };

        ImportRequest WithHogar(ImportCategoryRequest changed) => valid with { Categories = Set(valid.Categories, 0, changed) };
        ImportRequest WithComida(ImportConceptRequest changed) => WithHogar(hogar with { Concepts = Set(hogar.Concepts, 0, changed) });
        ImportRequest WithIncome(ImportIncomeRequest changed) => valid with { Income = Set(valid.Income, 0, changed) };
        ImportRequest WithShare(ImportAllocationRequest? changed) => valid with { Allocations = Set(valid.Allocations, 0, changed) };
        ImportRequest WithMovement(ImportMovementRequest? changed) => valid with { Movements = Set(valid.Movements, 0, changed) };
    }

    /// <summary>A copy of the list with one item replaced (null too: a file can hold one).</summary>
    private static List<T> Set<T>(IReadOnlyList<T>? list, int index, T? item)
    {
        var copy = list!.ToList();
        copy[index] = item!;
        return copy;
    }
}
