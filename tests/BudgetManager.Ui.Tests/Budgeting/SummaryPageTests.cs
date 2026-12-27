using System.Net;
using BudgetManager.Contracts.Budgeting;
using BudgetManager.Domain.Categories;
using BudgetManager.Ui.Shell;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace BudgetManager.Ui.Tests.Budgeting;

/// <summary>«Resumen» and its year (D34, #153). Today is 13 December 2026 (UTC). Names and amounts are made up (D12).</summary>
public class SummaryPageTests : UiTestContext
{
    private static readonly Guid HomeId = Guid.CreateVersion7();
    private static readonly Guid Rent = Guid.CreateVersion7();

    // Hogar spends 1.000.000 a month from January to November and 2.000.000 in March; December is in progress.
    private static readonly decimal[] HomeSpent = [1_000_000m, 1_000_000m, 2_000_000m, 1_000_000m, 1_000_000m, 1_000_000m, 1_000_000m, 1_000_000m, 1_000_000m, 1_000_000m, 1_000_000m, 4_000_000m];

    private static readonly CategoryYearResponse Home = new(
        HomeId, "Hogar", false, "#7FB2FF", CategoryKind.Spending, YearData.Months((1, 1_200_000m)), HomeSpent,
        [
            new ConceptYearResponse(Guid.CreateVersion7(), "Vivienda", false, HomeSpent,
            [
                new RubroYearResponse(Rent, "Arriendo", false, YearData.Months((1, 600_000m), (2, 600_000m))),
                new RubroYearResponse(Guid.CreateVersion7(), "Servicios", true, YearData.Months((3, 1_250_500m))),
            ]),
        ],
        new decimal[12]);

    private static readonly CategoryYearResponse Trips = new(
        Guid.CreateVersion7(), "Viajes", false, "#F5C451", CategoryKind.Fund, new decimal[12], YearData.Months((7, 3_000_000m)), [], new decimal[12]);

    private static readonly CategoryYearResponse Savings = new(
        Guid.CreateVersion7(), "Ahorro", false, "#5BD46A", CategoryKind.Savings, new decimal[12], YearData.Months((1, 500_000m), (2, 700_000m)), [], new decimal[12]);

    private static readonly CategoryYearResponse Old = new(
        Guid.CreateVersion7(), "Viejo", true, "#8FA3B8", CategoryKind.Spending, new decimal[12], YearData.Months((2, 10_000m)), [], new decimal[12]);

    public SummaryPageTests()
    {
        Api.Answer("api/summary/2026", new YearSummaryResponse(2026, new(2026, 1, 1), YearData.Months((1, 6_000_000m), (2, 6_000_000m)), [Home, Trips, Savings, Old]));
        Api.Answer("api/summary/2025", new YearSummaryResponse(2025, new(2025, 6, 1), new decimal[12],
            [Home with { Spent = YearData.Months((6, 300_000m), (7, 600_000m)), Concepts = [] }]));
    }

    [Fact]
    public void The_year_says_what_was_spent_its_average_highest_month_and_what_was_saved()
    {
        var page = Open();

        Assert.Equal("Resumen", page.Find("h1").TextContent);
        Assert.Equal("2026", page.Find(".month-switcher .month").TextContent);
        var cards = page.Find(".summary-cards");
        Assert.Equal("$ 19.010.000", Text(cards, ".summary-spent")); // Hogar, Viajes, Viejo: not Ahorro
        Assert.Equal("Sin contar el ahorro · diciembre va en curso", Text(cards, ".summary-spent-note"));
        Assert.Equal("$ 1.364.545", Text(cards, ".summary-average")); // January to November: 15.010.000 / 11
        Assert.Equal("De enero a noviembre (los meses cerrados)", Text(cards, ".summary-average-note"));
        Assert.Equal("Julio", Text(cards, ".summary-highest")); // Viajes' 3.000.000 on top; December isn't counted
        Assert.Equal("$ 4.000.000 · 193 % sobre el promedio", Text(cards, ".summary-highest-note"));
        Assert.Equal("$ 1.200.000", Text(cards, ".summary-saved"));
        Assert.Equal("10 % de lo que entró", Text(cards, ".summary-saved-note"));
    }

    [Fact]
    public void Each_category_reads_month_by_month_in_millones_or_mil_with_its_total_average_and_share()
    {
        var page = Open();

        var head = page.FindAll(".summary-table thead th").Select(th => Spaces(th.TextContent.Trim())).ToList();
        Assert.Equal(["Categoría", "Ene", "Feb", "Mar"], head[..4]);
        Assert.Equal("Dic · (en curso)", head[12]);
        Assert.Equal(["Total", "Promedio", "% del gasto"], head[13..]);
        var rows = page.FindAll(".summary-category");
        Assert.Equal(["Hogar", "Viajes", "Ahorro", "Viejo Archivado"], rows.Select(r => Clean(r.QuerySelector(".summary-toggle")!.TextContent)));
        var home = Cells(rows[0]);
        Assert.Equal(["1,00 M", "1,00 M", "2,00 M"], home[..3]);
        Assert.Equal(["4,00 M", "16,00 M", "1,09 M", "84 %"], home[11..]); // the average over the closed months
        var trips = Cells(rows[1]);
        Assert.Equal(("—", "3,00 M", "16 %"), (trips[0], trips[6], trips[^1]));
        Assert.Equal("—", Cells(rows[2])[^1]); // savings has no share of spending
        Assert.Equal("< 1 %", Cells(rows[3])[^1]); // the shares add up to 100 %: 84 + 16 + less than 1
        var foot = Cells(page.Find(".summary-table tfoot tr"));
        Assert.Equal(["1,00 M", "1,01 M", "2,00 M"], foot[..3]);
        Assert.Equal(["19,01 M", "1,36 M", "100 %"], foot[12..]);
    }

    [Fact]
    public void A_figure_links_to_its_months_movements_says_its_full_amount_and_is_tinted_by_its_busiest_month()
    {
        var page = Open();

        var march = page.FindAll(".summary-category")[0].QuerySelectorAll("td")[2];
        var link = march.QuerySelector("a")!;
        Assert.Equal($"movements?mes=2026-03&categoria={HomeId}", link.GetAttribute("href"));
        Assert.Equal("Hogar, marzo de 2026: $ 2.000.000", Spaces(link.GetAttribute("title")!));
        Assert.Equal("--swatch: #7FB2FF; --heat: 20%", march.GetAttribute("style")); // 2.000.000 of the busiest 4.000.000
        var empty = page.FindAll(".summary-category")[1].QuerySelectorAll("td")[0];
        Assert.Equal("—", empty.TextContent);
        Assert.Null(empty.QuerySelector("a"));
    }

    [Fact]
    public void A_month_that_got_money_back_and_a_colour_outside_the_palette_have_no_tint()
    {
        Api.Answer("api/summary/2026", new YearSummaryResponse(2026, new(2026, 1, 1), new decimal[12],
        [
            Home with { Spent = YearData.Months((1, -50_000m), (2, 100_000m)), Concepts = [] },
            Trips with { Color = "#123456" },
        ]));

        var page = Open();

        var rows = page.FindAll(".summary-category");
        var refund = rows[0].QuerySelectorAll("td")[0];
        Assert.Equal(("-50 mil", (string?)null), (Spaces(refund.TextContent.Trim()), refund.GetAttribute("style"))); // its movements still link
        Assert.NotNull(refund.QuerySelector("a"));
        Assert.Null(rows[1].QuerySelectorAll("td")[6].GetAttribute("style"));
    }

    [Fact]
    public void A_year_with_a_plan_and_no_spending_yet_has_no_shares()
    {
        Api.Answer("api/summary/2026", new YearSummaryResponse(2026, new(2026, 12, 1), YearData.Months((12, 1_000_000m)),
            [Home with { Targets = YearData.Months((12, 500_000m)), Spent = new decimal[12], Concepts = [] }]));

        var page = Open();

        Assert.Equal(["0", "—", "—"], Cells(page.Find(".summary-table tfoot tr"))[12..]);
        Assert.Equal("—", Cells(page.Find(".summary-category"))[^1]);
    }

    [Fact]
    public void A_category_opens_onto_its_concepts_and_their_rubros_archived_ones_marked()
    {
        var page = Open();
        Assert.Empty(page.FindAll(".summary-concept, .summary-rubro"));

        page.Find(".summary-toggle").Click();

        var details = page.FindAll(".summary-concept, .summary-rubro");
        Assert.Equal(
            [("summary-concept", "Vivienda"), ("summary-rubro", "Arriendo"), ("summary-rubro", "Servicios Archivado")],
            details.Select(r => (r.ClassName!, Clean(r.QuerySelector("th")!.TextContent))));
        Assert.Equal("true", page.Find(".summary-toggle").GetAttribute("aria-expanded"));
        Assert.Equal(["—", "—", "1,25 M"], Cells(details[2])[..3]); // $ 1.250.500
        Assert.Equal(["16,00 M", "1,09 M", "100 %"], Cells(details[0])[12..]); // the only concept with spending
        Assert.Equal(["1,20 M", "109 mil", "49 %"], Cells(details[1])[12..]); // the rubros' shares add up too: 1.200.000 of 2.450.500
        var arriendo = details[1].QuerySelector("a")!;
        Assert.Equal($"movements?mes=2026-01&categoria={HomeId}", arriendo.GetAttribute("href")); // its category's movements
        Assert.Equal("Arriendo, enero de 2026: $ 600.000 (abre los movimientos de Hogar)", Spaces(arriendo.GetAttribute("title")!));

        page.Find(".summary-toggle").Click();

        Assert.Empty(page.FindAll(".summary-concept, .summary-rubro"));
    }

    // A phone list row's figures: its amount in full, and its share of spending when it has one.
    private static (string Amount, string? Share) Figures(AngleSharp.Dom.IElement row)
    {
        var figures = row.QuerySelector(".summary-list-figures")!;
        return (Spaces(figures.ChildNodes[0].TextContent), figures.QuerySelector(".summary-list-share") is { } share ? Spaces(share.TextContent) : null);
    }

    [Fact]
    public void On_a_phone_each_category_reads_its_total_in_full_its_share_and_average_as_the_table_does()
    {
        var page = Open();

        var rows = page.FindAll(".summary-list-category");
        var table = page.FindAll("tbody .summary-category");
        Assert.Equal(["Hogar", "Viajes", "Ahorro", "Viejo Archivado"], rows.Select(r => Clean(r.QuerySelector(".summary-toggle-name")!.TextContent)));
        Assert.Equal([("$ 16.000.000", "84 % del gasto"), ("$ 3.000.000", "16 % del gasto"), ("$ 1.200.000", null), ("$ 10.000", "< 1 % del gasto")], rows.Select(Figures)); // Ahorro: no share of spending
        Assert.Equal(table.Select(r => Cells(r)[14]).Where(s => s != "—").Select(s => $"{s} del gasto"), rows.Select(Figures).Where(f => f.Share is not null).Select(f => f.Share)); // the table's
        Assert.Equal("Promedio por mes: $ 1.090.909", Spaces(rows[0].QuerySelector(".summary-list-note")!.TextContent)); // 12.000.000 over the 11 closed months
        Assert.Equal("Total gastos $ 19.010.000", Clean(page.Find(".summary-list-total").TextContent));
    }

    [Fact]
    public void On_a_phone_an_opened_category_shows_its_months_each_opening_its_movements_then_its_concepts_and_rubros()
    {
        var page = Open();
        Assert.Empty(page.FindAll(".summary-list-months, .summary-list-concept, .summary-list-rubro"));

        page.Find(".summary-list-toggle").Click();

        var months = page.FindAll(".summary-list-months a");
        Assert.Equal(12, months.Count); // Hogar spent every month
        Assert.Equal(($"movements?mes=2026-01&categoria={HomeId}", "Ene $ 1.000.000: movimientos de Hogar, enero de 2026", "Ene$ 1.000.000"), // its name starts with what it shows
            (months[0].GetAttribute("href"), Spaces(months[0].GetAttribute("aria-label")!), Spaces(months[0].TextContent)));
        Assert.Equal(("Dic $ 4.000.000 (en curso): movimientos de Hogar, diciembre de 2026", "Dic · (en curso)$ 4.000.000"), (Spaces(months[11].GetAttribute("aria-label")!), Spaces(months[11].TextContent)));
        var details = page.FindAll(".summary-list-concept, .summary-list-rubro");
        Assert.Equal(
            [("summary-list-concept", "Vivienda", ("$ 16.000.000", (string?)"100 % del gasto")), ("summary-list-rubro", "Arriendo", ("$ 1.200.000", "49 % del gasto")), ("summary-list-rubro", "Servicios Archivado", ("$ 1.250.500", "51 % del gasto"))],
            details.Select(d => (d.ClassName!, Clean(d.QuerySelector(".summary-list-name")!.TextContent), Figures(d))));
        Assert.Equal(("true", "true"), (page.Find(".summary-list-toggle").GetAttribute("aria-expanded"), page.Find(".summary-toggle").GetAttribute("aria-expanded"))); // the same category is open in both

        page.Find(".summary-list-toggle").Click();

        Assert.Empty(page.FindAll(".summary-list-months, .summary-list-concept, .summary-list-rubro, .summary-concept"));
    }

    [Fact]
    public void On_a_phone_a_month_that_spent_nothing_opens_nothing()
    {
        var page = Open();

        page.FindAll(".summary-list-toggle")[1].Click(); // Viajes: July only

        var months = page.FindAll(".summary-list-months li");
        Assert.Equal(("Jul$ 3.000.000", "Ene—"), (Spaces(Assert.Single(page.FindAll(".summary-list-months a")).TextContent), Spaces(months[0].TextContent)));
        Assert.Equal("span", months[0].FirstElementChild!.LocalName);
        Assert.Equal("Dic · (en curso)—", Spaces(months[11].TextContent)); // in progress, though it spent nothing
        Assert.Equal("true", months[11].QuerySelector(".summary-now")!.GetAttribute("aria-hidden"));
    }

    [Fact]
    public void A_past_year_counts_its_months_from_the_budgets_start_and_has_none_in_progress()
    {
        var page = Open("/summary?anio=2025");

        Assert.Equal("2025", page.Find(".month-switcher .month").TextContent);
        var cards = page.Find(".summary-cards");
        Assert.Equal("Sin contar el ahorro", Text(cards, ".summary-spent-note"));
        Assert.Equal("$ 128.571", Text(cards, ".summary-average")); // June to December: 900.000 / 7
        Assert.Equal("De junio a diciembre (los meses cerrados)", Text(cards, ".summary-average-note"));
        Assert.Empty(page.FindAll(".summary-now"));
        Assert.Empty(page.FindAll(".summary-saved")); // no savings category that year
    }

    [Fact]
    public void The_arrows_go_from_the_budgets_first_year_to_this_one()
    {
        var page = Open();
        var navigation = Services.GetRequiredService<NavigationManager>();
        Assert.True(Button(page, "Año siguiente").HasAttribute("disabled")); // this year
        Assert.True(Button(page, "Año anterior").HasAttribute("disabled")); // the budget starts in 2026

        Api.Answer("api/summary/2026", new YearSummaryResponse(2026, new(2025, 6, 1), new decimal[12], [Home]));
        page.Find("[aria-label='Actualizar']").Click();
        page.WaitForAssertion(() => Assert.False(Button(page, "Año anterior").HasAttribute("disabled")));
        Button(page, "Año anterior").Click();

        Assert.EndsWith("/summary?anio=2025", navigation.Uri, StringComparison.Ordinal);
        page.WaitForAssertion(() => Assert.Equal("2025", page.Find(".month-switcher .month").TextContent));
        Button(page, "Año siguiente").Click();

        Assert.EndsWith("/summary?anio=2026", navigation.Uri, StringComparison.Ordinal);
        page.WaitForAssertion(() => Assert.Equal("2026", page.Find(".month-switcher .month").TextContent));
    }

    [Fact]
    public void Este_anio_goes_straight_back_to_this_year()
    {
        Api.Answer("api/summary/2024", new YearSummaryResponse(2024, new(2024, 1, 1), new decimal[12], [Home]));
        var page = Open("/summary?anio=2024"); // two years back
        page.WaitForAssertion(() => Assert.Equal("2024", page.Find(".month-switcher .month").TextContent));
        var navigation = Services.GetRequiredService<NavigationManager>();

        page.Find(".month-today").Click();

        Assert.EndsWith("/summary?anio=2026", navigation.Uri, StringComparison.Ordinal);
        page.WaitForAssertion(() => Assert.Equal("2026", page.Find(".month-switcher .month").TextContent));
        Assert.Contains("idle", page.Find(".month-today").ClassList); // this year: its place kept, unseen
    }

    [Fact]
    public void Este_anio_shows_by_the_year_on_screen_and_a_second_tap_while_it_loads_moves_nothing()
    {
        Api.Answer("api/summary/2024", new YearSummaryResponse(2024, new(2024, 1, 1), new decimal[12], [Home]));
        var page = Open("/summary?anio=2024");
        page.WaitForAssertion(() => Assert.Equal("2024", page.Find(".month-switcher .month").TextContent));
        var held = Api.Hold("api/summary/2026");
        var navigation = (Bunit.TestDoubles.BunitNavigationManager)Services.GetRequiredService<NavigationManager>();

        page.Find(".month-today").Click(); // 2026 on its way, 2024 still on screen
        var moves = navigation.History.Count;

        Assert.DoesNotContain("idle", page.Find(".month-today").ClassList);
        page.Find(".month-today").Click();
        Assert.Equal(moves, navigation.History.Count); // already asked for: only the focus
        held.SetResult();
        page.WaitForAssertion(() => Assert.Equal("2026", page.Find(".month-switcher .month").TextContent));
    }

    [Fact]
    public void Este_anio_moves_nothing_once_the_screen_was_left()
    {
        Api.Answer("api/summary/2024", new YearSummaryResponse(2024, new(2024, 1, 1), new decimal[12], [Home]));
        var page = Open("/summary?anio=2024");
        page.WaitForAssertion(() => Assert.Equal("2024", page.Find(".month-switcher .month").TextContent));
        var focus = JSInterop.SetupVoid("Blazor._internal.domWrapper.focus", _ => true); // the focus call, held
        var navigation = Services.GetRequiredService<NavigationManager>();

        page.Find(".month-today").Click();
        navigation.NavigateTo("/movements"); // another tab, before the focus call ends
        focus.SetVoidResult();

        page.WaitForAssertion(() => Assert.Contains("/movements", navigation.Uri, StringComparison.Ordinal)); // not back to Resumen
    }

    [Fact]
    public void Este_anio_comes_back_from_a_year_ahead_too()
    {
        Api.Answer("api/summary/2027", new YearSummaryResponse(2027, new(2026, 1, 1), new decimal[12], [Home]));
        var page = Open("/summary?anio=2027");
        page.WaitForAssertion(() => Assert.Equal("2027", page.Find(".month-switcher .month").TextContent));

        page.Find(".month-today").Click();

        Assert.EndsWith("/summary?anio=2026", Services.GetRequiredService<NavigationManager>().Uri, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/summary?anio=1999")]
    [InlineData("/summary?anio=2028")]
    [InlineData("/summary?anio=dos")]
    [InlineData("/summary?anio=+2025")] // only plain digits
    public void A_year_entries_cant_have_shows_this_one(string address)
    {
        var page = Open(address);

        Assert.Equal("2026", page.Find(".month-switcher .month").TextContent);
    }

    [Fact]
    public void Without_closed_months_there_is_no_average_nor_highest_month_and_it_says_when_the_budget_starts()
    {
        Api.Answer("api/summary/2026", new YearSummaryResponse(2026, new(2026, 12, 1), new decimal[12], [Home with { Spent = YearData.Months((12, 50_000m)), Concepts = [] }]));

        var page = Open();

        var cards = page.Find(".summary-cards");
        Assert.Equal(("—", "El presupuesto empieza en diciembre de 2026"), (Text(cards, ".summary-average"), Text(cards, ".summary-average-note")));
        Assert.Empty(cards.QuerySelectorAll(".summary-highest, .summary-saved"));
        Assert.Equal("—", Cells(page.Find(".summary-category"))[^2]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("2026-01-01")] // a budget started before it: nothing to say about its start
    [InlineData("2027-01-01")] // one starting with it, in January: nothing either
    public void A_year_still_to_come_has_no_closed_months_yet(string? start)
    {
        Api.Answer("api/summary/2027", new YearSummaryResponse(2027, start is null ? null : DateOnly.Parse(start, System.Globalization.CultureInfo.InvariantCulture), new decimal[12],
            [Home with { Spent = YearData.Months((1, 50_000m)), Concepts = [] }]));

        var page = Open("/summary?anio=2027");

        Assert.Equal("Aún no hay meses cerrados", Text(page.Find(".summary-cards"), ".summary-average-note"));
    }

    [Fact]
    public void A_year_whose_closed_months_spent_nothing_has_no_highest_month()
    {
        Api.Answer("api/summary/2026", new YearSummaryResponse(2026, new(2026, 1, 1), new decimal[12], [Savings]));

        var page = Open();

        Assert.Equal("$ 0", Text(page.Find(".summary-cards"), ".summary-average"));
        Assert.Empty(page.FindAll(".summary-highest"));
    }

    [Fact]
    public void While_another_year_loads_the_heading_names_the_one_on_screen()
    {
        Api.Answer("api/summary/2026", new YearSummaryResponse(2026, new(2025, 6, 1), new decimal[12], [Home]));
        var held = Api.Hold("api/summary/2025");
        var page = Open();

        Button(page, "Año anterior").Click();

        Assert.Equal("2026", page.Find(".month-switcher .month").TextContent); // 2026's figures still show
        held.SetResult();
        page.WaitForAssertion(() => Assert.Equal("2025", page.Find(".month-switcher .month").TextContent));
    }

    [Fact]
    public void A_year_that_fails_to_load_leaves_the_one_shown_in_the_heading_and_the_address()
    {
        Api.Answer("api/summary/2026", new YearSummaryResponse(2026, new(2025, 6, 1), new decimal[12], [Home]));
        Api.FailOnce("api/summary/2025", HttpStatusCode.InternalServerError);
        var page = Open();
        var navigation = Services.GetRequiredService<NavigationManager>();

        Button(page, "Año anterior").Click();

        page.WaitForAssertion(() => Assert.EndsWith("/summary?anio=2026", navigation.Uri, StringComparison.Ordinal));
        Assert.Equal("2026", page.Find(".month-switcher .month").TextContent);
        Assert.Equal("$ 16.000.000", Text(page.Find(".summary-cards"), ".summary-spent")); // 2026's, under 2026
        Assert.Single(Api.To("api/summary/2026")); // back to the year shown, without loading it again
    }

    [Fact]
    public async Task A_year_that_fails_once_the_screen_was_left_changes_nothing()
    {
        Api.Answer("api/summary/2026", new YearSummaryResponse(2026, new(2025, 6, 1), new decimal[12], [Home]));
        var held = Api.Hold("api/summary/2025");
        Api.FailOnce("api/summary/2025", HttpStatusCode.InternalServerError);
        var page = Open();
        var navigation = Services.GetRequiredService<NavigationManager>();
        Button(page, "Año anterior").Click();

        await DisposeComponentsAsync(); // left while 2025 loads
        held.SetResult();
        for (var i = 0; i < 50 && !navigation.Uri.EndsWith("anio=2026", StringComparison.Ordinal); i++)
        {
            await Task.Delay(10, Xunit.TestContext.Current.CancellationToken); // time for the failed load to come back
        }

        Assert.EndsWith("/summary?anio=2025", navigation.Uri, StringComparison.Ordinal); // not put back to 2026
    }

    [Fact]
    public void Two_quick_taps_go_two_years_and_replace_the_address()
    {
        Api.Answer("api/summary/2026", new YearSummaryResponse(2026, new(2024, 1, 1), new decimal[12], [Home]));
        Api.Answer("api/summary/2024", new YearSummaryResponse(2024, new(2024, 1, 1), new decimal[12], [Home with { Spent = YearData.Months((3, 70_000m)), Concepts = [] }]));
        var held = Api.Hold("api/summary/2025");
        var page = Open();
        var navigation = Services.GetRequiredService<NavigationManager>();

        Button(page, "Año anterior").Click();
        Button(page, "Año anterior").Click(); // while 2025 still loads

        Assert.EndsWith("/summary?anio=2024", navigation.Uri, StringComparison.Ordinal);
        page.WaitForAssertion(() => Assert.Equal("2024", page.Find(".month-switcher .month").TextContent));
        held.SetResult(); // 2025's late answer is overtaken: ignored
        Assert.Equal("2024", page.Find(".month-switcher .month").TextContent);
        Assert.Equal(NavigationState.Replace, LastNavigation(navigation));
    }

    [Fact]
    public void With_one_closed_month_it_says_so_and_saving_without_income_has_no_share()
    {
        Api.Answer("api/summary/2026", new YearSummaryResponse(2026, new(2026, 11, 1), new decimal[12],
            [Home with { Spent = YearData.Months((11, 50_000m)), Concepts = [] }, Savings]));

        var page = Open();

        var cards = page.Find(".summary-cards");
        Assert.Equal("Noviembre (el único mes cerrado)", Text(cards, ".summary-average-note"));
        Assert.Equal("$ 50.000", Text(cards, ".summary-highest-note")); // its own average: nothing above it
        Assert.Null(cards.QuerySelector(".summary-saved-note"));
    }

    [Fact]
    public void A_year_with_nothing_planned_nor_spent_says_so()
    {
        Api.Answer("api/summary/2026", new YearSummaryResponse(2026, null, new decimal[12], []));

        var page = Open();

        Assert.Equal("Nada planeado ni gastado en 2026.", page.Find(".empty").TextContent);
        Assert.Empty(page.FindAll(".summary-table"));
    }

    [Fact]
    public void A_year_that_cant_be_loaded_offers_to_try_again()
    {
        Api.FailOnce("api/summary/2026", HttpStatusCode.InternalServerError);

        var page = Navigate();

        page.WaitForAssertion(() => Assert.Contains("No se pudo cargar el resumen del año.", page.Markup, StringComparison.Ordinal));
    }

    [Fact]
    public void Resumen_is_in_the_sidebar_after_presupuesto()
    {
        var page = Open();

        var link = page.FindAll(".shell-sidebar nav a").Single(a => a.TextContent.Contains("Resumen", StringComparison.Ordinal));
        Assert.Equal("summary", link.GetAttribute("href"));
        Assert.Equal("page", link.GetAttribute("aria-current"));
    }

    private static NavigationState LastNavigation(NavigationManager navigation) =>
        ((Bunit.TestDoubles.BunitNavigationManager)navigation).History.First().Options.ReplaceHistoryEntry ? NavigationState.Replace : NavigationState.Push;

    private enum NavigationState
    {
        Push,
        Replace,
    }

    private static List<string> Cells(AngleSharp.Dom.IElement row) => [.. row.QuerySelectorAll("td").Select(td => Spaces(td.TextContent.Trim()))];

    private static AngleSharp.Dom.IElement Button(IRenderedComponent<Routes> page, string label) => page.Find($"button[aria-label='{label}']");

    private static string Text(AngleSharp.Dom.IElement scope, string selector) => Spaces(scope.QuerySelector(selector)!.TextContent.Trim());

    private IRenderedComponent<Routes> Navigate(string address = "/summary")
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(address);
        return Render<Routes>();
    }

    private IRenderedComponent<Routes> Open(string address = "/summary")
    {
        var page = Navigate(address);
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll(".summary-cards, .empty")));
        return page;
    }
}
