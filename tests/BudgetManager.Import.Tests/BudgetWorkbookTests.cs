using BudgetManager.Contracts.Import;
using BudgetManager.Domain.Budgeting;
using BudgetManager.Import.Reading;
using BudgetManager.Import.Workbooks;

namespace BudgetManager.Import.Tests;

/// <summary>Reading the family workbook (#27, D30). Everything is made up (D12).</summary>
public class BudgetWorkbookTests
{
    private static readonly DateOnly January = new(2026, 1, 1);
    private static readonly DateOnly February = new(2026, 2, 1);

    // ---- What is read

    [Fact]
    public void The_tree_opening_balances_income_shares_and_movements_are_read()
    {
        var result = Read(Family.Workbook());

        var request = result.Request!;
        Assert.Equal((January, February), (request.FirstMonth!.Value, request.LastMonth!.Value));
        Assert.Equal(
            [("Hogar", 100_000m, "Vivienda", "Arriendo|Servicios"), ("Hogar", 100_000m, "Comida", "Mercado"), ("Ahorros", -20_000m, "Ahorros", "Fondo")],
            request.Categories!.SelectMany(c => c.Concepts!.Select(n => (c.Name, c.OpeningBalance!.Value, n.Name, string.Join('|', n.Rubros!)))));
        Assert.Equal(
            [
                new ImportIncomeRequest("Ana", IncomeKind.Salary, January, 3_000_000m),
                new ImportIncomeRequest("Ana", IncomeKind.Salary, February, 3_000_000m),
                new ImportIncomeRequest("Luis", IncomeKind.Salary, January, 2_000_000m),
                new ImportIncomeRequest(null, IncomeKind.Other, January, 500_000m),
            ],
            request.Income);
        Assert.Equal([("Hogar", 0.6m), ("Ahorros", 0.4m), ("Hogar", 0.5m), ("Ahorros", 0.5m)], request.Allocations!.Select(a => (a.Category, a.Share!.Value)));
        Assert.Equal(
            [
                ("Arriendo", new DateOnly(2026, 1, 1), 1_000_000m),
                ("Mercado", new DateOnly(2026, 1, 5), 100_000m), ("Mercado", new DateOnly(2026, 1, 5), 50_000m), ("Mercado", new DateOnly(2026, 1, 5), -20_000m),
                ("Fondo", new DateOnly(2026, 1, 10), 500_000m),
                ("Servicios", new DateOnly(2026, 2, 3), 200_000m),
            ],
            request.Movements!.Select(m => (m.Rubro, m.OccurredOn!.Value, m.Amount!.Value)));
        Assert.All(Check.Compare(request, result.Summary, result.Months), line => Assert.True(line.Matches, $"{line.Category} {line.Month} {line.Figure}"));
        Assert.Contains(result.Findings, f => !f.IsError && f.Where == "BUDGET!E5" && f.What.Contains("prima", StringComparison.Ordinal));
        Assert.Contains(result.Findings, f => !f.IsError && f.Where == "PPTO. MES!C78" && f.What.Contains("\"Ahorros\"", StringComparison.Ordinal));
    }

    [Fact]
    public void Months_after_the_last_one_are_left_out()
    {
        var result = BudgetWorkbook.Read(Workbook.Open(Family.Workbook().Save()), January, Family.Earners);

        Assert.DoesNotContain(result.Request!.Movements!, m => m.OccurredOn!.Value.Month == 2);
        Assert.Equal(2, result.Request.Allocations!.Count);
        Assert.Equal([January], result.Months);
    }

    [Fact]
    public void A_tab_named_with_spaces_around_it_is_found()
    {
        var book = Family.Workbook();
        var february = book.Tab("FEBRERO");
        book.Remove("FEBRERO");
        foreach (var (key, value) in february)
        {
            book.Tab(" FEBRERO")[key] = value;
        }

        Assert.Equal(6, Read(book).Request!.Movements!.Count);
    }

    [Fact]
    public void A_workbook_whose_text_is_all_inline_is_read_too()
    {
        var book = Family.Workbook();
        foreach (var tab in new[] { "ENERO", "FEBRERO", "BUDGET", "PPTO. MES" })
        {
            var cells = book.Tab(tab);
            foreach (var (key, value) in cells.ToList())
            {
                if (value is string text)
                {
                    cells[key] = new TestWorkbook.Inline(text);
                }
            }
        }

        Assert.Equal(6, Read(book).Request!.Movements!.Count);
    }

    // ---- The days

    [Fact]
    public void A_day_is_its_columns_position_whatever_the_header_says()
    {
        var book = Family.Workbook();
        var february = book.Tab("FEBRERO");
        february.Remove((Family.Day(2), 4));       // a missing header cell
        february[(Family.Day(3), 4)] = "tres";      // and one typed as text
        february[(Family.Day(4), 6)] = 1_000m;

        var result = Read(book);

        Assert.Equal([new DateOnly(2026, 2, 3), new DateOnly(2026, 2, 4)], result.Request!.Movements!.Where(m => m.Rubro == "Servicios").Select(m => m.OccurredOn!.Value));
    }

    [Fact]
    public void An_amount_on_a_day_the_month_doesnt_have_is_an_error()
    {
        var book = Family.Workbook();
        book.Tab("FEBRERO")[(Family.Day(29), 5)] = 10_000m;

        var result = Read(book);

        Assert.Null(result.Request);
        Assert.Contains(result.Findings, f => f.IsError && f.Where == $"FEBRERO!{Family.Day(29)}5" && f.What.Contains("day 29", StringComparison.Ordinal));
    }

    [Fact]
    public void Columns_after_the_total_column_arent_days()
    {
        var book = Family.Workbook();
        book.Tab("FEBRERO")[(Family.Day(31), 5)] = 10_000m; // past TOTAL (after day 29 in this tab)

        Assert.Equal(6, Read(book).Request!.Movements!.Count);
    }

    // ---- Amounts

    [Fact]
    public void A_formula_that_isnt_a_plain_sum_is_kept_as_one_movement_and_noted()
    {
        var book = Family.Workbook();
        book.Tab("FEBRERO")[(Family.Day(4), 7)] = new Formula("3*15000", 45_000m);

        var result = Read(book);

        Assert.Contains(result.Request!.Movements!, m => m.Rubro == "Mercado" && m.OccurredOn == new DateOnly(2026, 2, 4) && m.Amount == 45_000m);
        Assert.Contains(result.Findings, f => !f.IsError && f.Where == $"FEBRERO!{Family.Day(4)}7");
    }

    [Fact]
    public void Amounts_beyond_the_cent_are_rounded_half_up_as_the_app_does_and_noted()
    {
        var book = Family.Workbook();
        book.Tab("FEBRERO")[(Family.Day(4), 8)] = 1234.567891m;
        book.Tab("BUDGET")[("F", 6)] = 1_000_000.125m; // half a cent: up, not to the even cent
        book.Tab("PPTO. MES")[("B", 77)] = 100_000.255m;

        var result = Read(book);

        Assert.Contains(result.Request!.Movements!, m => m.Amount == 1234.57m);
        Assert.Contains(result.Request.Income!, i => i.Amount == 1_000_000.13m);
        Assert.Equal(100_000.26m, result.Request.Categories![0].OpeningBalance);
        Assert.Equal(3, result.Findings.Count(f => !f.IsError && f.What.StartsWith("Rounded to the cent", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData("FEBRERO", 5, "movement")]  // a movement
    [InlineData("BUDGET", 6, "income")]     // an income
    [InlineData("PPTO. MES", 77, "opening")] // an opening balance
    public void An_amount_too_large_is_an_error_with_the_apps_own_message(string tab, int row, string what)
    {
        var book = Family.Workbook();
        var cell = what == "movement" ? (Family.Day(4), row) : (what == "income" ? "F" : "B", row);
        book.Tab(tab)[cell] = 1_000_000_000_000m;

        var result = Read(book);

        Assert.Null(result.Request);
        Assert.Contains(result.Findings, f => f.IsError && f.What.Contains("12", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_cell_that_isnt_a_number_is_an_error_where_it_is(bool boolean)
    {
        var book = Family.Workbook();
        book.Tab("FEBRERO")[(Family.Day(4), 5)] = new TestWorkbook.NotANumber(boolean ? "1" : "#N/A", boolean);
        book.Tab("FEBRERO")[(Family.Day(6), 5)] = "pagado";
        book.Tab("BUDGET")[("F", 6)] = new TestWorkbook.NotANumber("#REF!");
        book.Tab("PPTO. MES")[("F", 64)] = new TestWorkbook.NotANumber("#DIV/0!");
        book.Tab("PPTO. MES")[("B", 78)] = "ninguno";

        var result = Read(book);

        Assert.Null(result.Request);
        string[] expected = [$"FEBRERO!{Family.Day(4)}5", $"FEBRERO!{Family.Day(6)}5", "BUDGET!F6", "PPTO. MES!B78", "PPTO. MES!F64"];
        Assert.Equal(expected.Order(StringComparer.Ordinal), result.Findings.Where(f => f.IsError).Select(f => f.Where).Order(StringComparer.Ordinal));
    }

    // ---- The tree

    [Fact]
    public void A_month_whose_tree_differs_from_january_is_an_error()
    {
        var book = Family.Workbook();
        book.Tab("FEBRERO")[("C", 6)] = "Energía";

        var result = Read(book);

        Assert.Null(result.Request);
        Assert.Contains(result.Findings, f => f.IsError && f.Where == "FEBRERO" && f.What.Contains("tree", StringComparison.Ordinal));
    }

    [Fact]
    public void Names_compare_as_the_app_does_and_movements_take_januarys_spelling()
    {
        var accents = Family.Workbook();
        accents.Tab("ENERO")[("C", 6)] = "Energía";
        accents.Tab("FEBRERO")[("C", 6)] = "Energia"; // accents count, as in the app: not the same rubro
        Assert.Contains(Read(accents).Findings, f => f.IsError && f.Where == "FEBRERO");

        var casing = Family.Workbook();
        casing.Tab("FEBRERO")[("C", 6)] = "SERVICIOS"; // case doesn't
        var result = Read(casing);

        Assert.Contains(result.Request!.Movements!, m => m.Rubro == "Servicios" && m.OccurredOn == new DateOnly(2026, 2, 3));
    }

    [Fact]
    public void Names_the_app_tells_apart_by_their_accents_are_two()
    {
        var book = Family.Workbook();
        foreach (var tab in new[] { "ENERO", "FEBRERO" })
        {
            book.Tab(tab)[("C", 6)] = "Café";
            book.Tab(tab)[("C", 7)] = "Cafe";
            book.Tab(tab).Remove(("B", 7)); // both under Vivienda
        }

        Assert.Equal(["Arriendo", "Café", "Cafe"], Read(book).Request!.Categories![0].Concepts![0].Rubros!);
    }

    [Theory]
    [InlineData("C", 6, "arriendo", "listed twice under Hogar › Vivienda")]
    [InlineData("B", 7, "VIVIENDA", "listed twice as a concept in Hogar")]
    [InlineData("A", 8, "hogar", "listed twice as a category")]
    public void A_name_listed_twice_as_the_app_compares_names_is_an_error(string column, int row, string name, string message)
    {
        var book = Family.Workbook();
        book.Tab("ENERO")[(column, row)] = name;

        var result = Read(book);

        Assert.Null(result.Request);
        Assert.Contains(result.Findings, f => f.IsError && f.Where == $"ENERO!{column}{row}" && f.What.Contains(message, StringComparison.Ordinal));
    }

    [Fact]
    public void A_new_category_starts_with_no_concept()
    {
        var book = Family.Workbook();
        book.Tab("ENERO").Remove(("B", 8)); // Ahorros, with no concept on its first row

        var result = Read(book);

        Assert.Contains(result.Findings, f => f.IsError && f.Where == "ENERO!C8" && f.What.Contains("no category or concept", StringComparison.Ordinal));
    }

    [Fact]
    public void Names_have_their_spaces_folded_and_a_refused_one_is_an_error()
    {
        var book = Family.Workbook();
        foreach (var tab in new[] { "ENERO", "FEBRERO" })
        {
            book.Tab(tab)[("B", 7)] = "Comida\n y  bebida";
            book.Tab(tab)[("C", 6)] = new TestWorkbook.Inline("Servicios\u200B"); // a zero-width space, which names can't hold
        }

        var result = Read(book);

        Assert.Contains(result.Findings, f => !f.IsError && f.Where == "ENERO!B7" && f.What.StartsWith("\"Comida y bebida\"", StringComparison.Ordinal));
        Assert.Contains(result.Findings, f => f.IsError && f.Where == "ENERO!C6");
        Assert.Null(result.Request);
    }

    // ---- Missing parts

    [Theory]
    [InlineData("ENERO")]
    [InlineData("FEBRERO")]
    [InlineData("BUDGET")]
    [InlineData("PPTO. MES")]
    public void A_missing_tab_is_an_error(string tab)
    {
        var book = Family.Workbook();
        book.Remove(tab);

        var result = Read(book);

        Assert.Null(result.Request);
        Assert.Contains(result.Findings, f => f.IsError && f.Where == tab && f.What.StartsWith("The workbook has no tab", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("ENERO", "A", 4)]
    [InlineData("FEBRERO", "A", 4)]
    [InlineData("FEBRERO", "TOTAL", 4)]
    public void A_month_tab_without_its_header_row_is_an_error(string tab, string column, int row)
    {
        var book = Family.Workbook();
        if (column == "TOTAL")
        {
            book.Tab(tab).Remove((Family.Day(30), row)); // February's TOTAL column
        }
        else
        {
            book.Tab(tab)[(column, row)] = "Otra cosa";
        }

        Assert.Contains(Read(book).Findings, f => f.IsError && f.Where == tab && f.What == MonthTab.NoHeader);
    }

    [Fact]
    public void Tables_without_their_total_row_are_read_to_where_they_end()
    {
        var book = Family.Workbook();
        foreach (var tab in new[] { "ENERO", "FEBRERO" })
        {
            book.Tab(tab).Remove(("B", 9));
        }

        book.Tab("BUDGET").Remove(("C", 8));
        book.Tab("BUDGET")[("E", 8)] = 5_500_000m; // a total with no label: the income table ends there

        var result = Read(book);

        Assert.Equal(6, result.Request!.Movements!.Count);
        Assert.Equal(4, result.Request.Income!.Count);
    }

    [Fact]
    public void An_income_table_at_the_end_of_its_tab_is_read_to_its_last_row()
    {
        var book = Family.Workbook();
        foreach (var key in book.Tab("BUDGET").Keys.Where(k => k.Row >= 8).ToList())
        {
            book.Tab("BUDGET").Remove(key);
        }

        var result = Read(book);

        Assert.Contains(result.Findings, f => f.IsError && f.What.StartsWith("No shares table", StringComparison.Ordinal));
        Assert.DoesNotContain(result.Findings, f => f.Where.StartsWith("BUDGET!C", StringComparison.Ordinal)); // every income row read
    }

    [Fact]
    public void An_earner_row_without_a_member_is_an_error()
    {
        var result = BudgetWorkbook.Read(Workbook.Open(Family.Workbook().Save()), February, new Dictionary<string, string> { ["SALARIO A"] = "Ana" });

        Assert.Contains(result.Findings, f => f.IsError && f.Where == "BUDGET!C6" && f.What.Contains("--earner \"SALARIO B=<member>\"", StringComparison.Ordinal));
    }

    [Fact]
    public void An_income_that_isnt_more_than_0_is_an_error()
    {
        var book = Family.Workbook();
        book.Tab("BUDGET")[("F", 6)] = -5m;

        Assert.Contains(Read(book).Findings, f => f.IsError && f.Where == "BUDGET!F6");
    }

    [Theory]
    [InlineData("C", 4, "Otra cosa")]
    [InlineData("C", 11, "Otra cosa")]
    [InlineData("F", 4, "febrerito")] // a month whose name isn't found
    [InlineData("F", 11, "febrerito")]
    public void A_missing_income_or_shares_table_is_an_error(string column, int row, string label)
    {
        var book = Family.Workbook();
        book.Tab("BUDGET")[(column, row)] = label;

        Assert.Contains(Read(book).Findings, f => f.IsError && f.Where == "BUDGET" && f.What.StartsWith("No ", StringComparison.Ordinal));
    }

    [Fact]
    public void Shares_lose_a_floats_noise_one_with_too_many_decimals_is_an_error_and_one_off_100_is_noted()
    {
        var book = Family.Workbook();
        book.Tab("BUDGET")[("E", 12)] = 0.60000000000000003m;
        book.Tab("BUDGET")[("E", 13)] = 0.33333m;
        book.Tab("BUDGET")[("F", 12)] = 0.4m;

        var result = Read(book);

        Assert.DoesNotContain(result.Findings, f => f.Where == "BUDGET!E12");
        Assert.Contains(result.Findings, f => f.IsError && f.Where == "BUDGET!E13");
        Assert.Contains(result.Findings, f => !f.IsError && f.Where == "BUDGET febrero" && f.What.Contains("90 %", StringComparison.Ordinal));
    }

    [Fact]
    public void A_summary_without_its_tables_is_an_error()
    {
        var book = Family.Workbook();
        var summary = book.Tab("PPTO. MES");
        summary[("B", 76)] = "Otra cosa";
        summary[("C", 88)] = "Otra cosa";
        summary.Remove(("C", 65));

        var result = Read(book);

        Assert.Contains(result.Findings, f => f.IsError && f.What.StartsWith("No opening balances", StringComparison.Ordinal));
        Assert.Contains(result.Findings, f => f.IsError && f.What.StartsWith("No \"DIFERENCIA VALOR REAL VS OBJETIVO\" table", StringComparison.Ordinal));
        Assert.Contains(result.Findings, f => f.IsError && f.Where == "PPTO. MES!C64" && f.What.Contains("2 category rows", StringComparison.Ordinal));
    }

    // ---- The check

    [Fact]
    public void A_figure_that_differs_from_the_summary_is_found_and_a_peso_of_rounding_isnt()
    {
        var book = Family.Workbook();
        book.Tab("PPTO. MES")[("E", 64)] = 1_130_001m; // a peso: the sheet doesn't round its targets
        book.Tab("PPTO. MES")[("F", 91)] = 3_000_000m;
        var result = Read(book);

        var line = Assert.Single(Check.Compare(result.Request!, result.Summary, result.Months), l => !l.Matches);

        Assert.Equal(("Ahorros", February, CheckFigure.Remaining, 3_180_000m, 3_000_000m), (line.Category, line.Month, line.Figure, line.Read, line.Sheet));
    }

    [Fact]
    public void Labels_match_ignoring_case_accents_and_spaces()
    {
        Assert.True(Labels.Same(" categoria ", "CATEGORÍA"));
        Assert.False(Labels.Same(null, "CATEGORÍA"));
        Assert.False(Labels.Same("Gastos", "Viajes"));
    }

    private static ReadResult Read(TestWorkbook book) => BudgetWorkbook.Read(Workbook.Open(book.Save()), February, Family.Earners);
}
