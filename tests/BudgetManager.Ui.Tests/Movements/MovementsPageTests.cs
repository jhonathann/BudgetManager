using System.Diagnostics;
using System.Net;
using BudgetManager.Contracts.Auth;
using BudgetManager.Contracts.Categories;
using BudgetManager.Contracts.Movements;
using BudgetManager.Domain.Categories;
using BudgetManager.Domain.Members;
using BudgetManager.Domain.Movements;
using BudgetManager.Ui.Movements;
using BudgetManager.Ui.Shell;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;

namespace BudgetManager.Ui.Tests.Movements;

/// <summary>The movements screen (#25). Today is Sunday 13 December 2026 (UTC). Names and amounts are made up (D12).</summary>
public partial class MovementsPageTests : UiTestContext
{
    private const string TreePath = "api/categories?includeArchived=true";

    private static readonly Guid AnaId = Member.MemberId; // signed in
    private static readonly Guid LuisId = Guid.CreateVersion7();

    private static readonly RubroResponse Supermercado = Rubro("Supermercado");
    private static readonly RubroResponse Plaza = Rubro("Plaza");
    private static readonly RubroResponse Almuerzos = Rubro("Almuerzos");
    private static readonly RubroResponse Energia = Rubro("Energía");
    private static readonly RubroResponse Gas = Rubro("Gas") with { ArchivedAt = Now.AddDays(-1) };
    private static readonly RubroResponse Tinto = Rubro("Tinto");

    private static readonly List<CategoryResponse> Tree =
    [
        Category("Comida", Concept("Mercado", Supermercado, Plaza), Concept("Restaurantes", Almuerzos)),
        Category("Hogar", Concept("Servicios", Energia, Gas)),
        Category("Ocio", Concept("Café", Tinto)),
    ];

    private static readonly MovementResponse Groceries = Movement(Supermercado, new(2026, 12, 1), 45_000m, "Éxito", null, AnaId);
    private static readonly MovementResponse GasBill = Movement(Gas, new(2026, 12, 5), 60_000m, null, null, AnaId);
    private static readonly MovementResponse Lunch = Movement(Almuerzos, new(2026, 12, 13), 23_000m, null, "Con Luis", LuisId);
    private static readonly MovementResponse Refund = Movement(Supermercado, new(2026, 12, 13), -5_000.5m, "Éxito", null, AnaId);

    private static readonly List<FamilyMemberResponse> Family = [new(AnaId, "Ana", true, "#5BD46A"), new(LuisId, "Luis", true, "#B69CFF")];

    public MovementsPageTests()
    {
        Api.Answer("api/members/names", Family);
        Api.Answer(TreePath, Tree);
        Api.Answer(MonthPath("2026-12"), new MovementMonthResponse(new(2026, 12, 1), 122_999.5m, [Groceries, GasBill, Lunch, Refund], []));
        Api.Answer(MonthPath("2026-11"), new MovementMonthResponse(new(2026, 11, 1), 0m, [], []));
    }

    // ---- Reading

    [Fact]
    public void Everyone_sees_the_months_movements_by_day_newest_first_with_totals()
    {
        var page = Open();

        Assert.Equal("Diciembre de 2026", page.Find(".month").TextContent);
        Assert.Equal("$ 123.000", Spaces(page.Find(".total").TextContent));
        Assert.Equal(["Domingo 13 de diciembre", "Sábado 5 de diciembre", "Martes 1 de diciembre"], page.FindAll(".day-heading").Select(e => e.TextContent));
        Assert.Equal(["$ 18.000", "$ 60.000", "$ 45.000"], page.FindAll(".day-total").Select(e => Spaces(e.TextContent)));
        Assert.Equal(["Supermercado", "Almuerzos", "Gas", "Supermercado"], page.FindAll(".movement-rubro").Select(e => e.TextContent)); // newest logged first
        Assert.Equal(["Comida › Mercado · Éxito", "Comida › Restaurantes", "Hogar › Servicios", "Comida › Mercado · Éxito"], page.FindAll(".movement-where").Select(e => e.TextContent));
        Assert.Equal(["Con Luis"], page.FindAll(".movement-note").Select(e => e.TextContent));
        Assert.Equal(["-$ 5.001", "$ 23.000", "$ 60.000", "$ 45.000"], page.FindAll(".movement-amount").Select(e => Spaces(e.TextContent)));
        Assert.Equal(["-$ 5.001"], page.FindAll(".movement-amount.success").Select(e => Spaces(e.TextContent)));
        Assert.Contains(page.FindAll("nav a, .mud-nav-link"), a => a.TextContent.Trim() == "Movimientos"); // in everyone's menu
    }

    [Fact]
    public void A_month_without_movements_says_how_to_add_some()
    {
        var page = Open();

        Arrow(page, "Mes anterior");

        page.WaitForAssertion(() => Assert.Equal("No hay movimientos en este mes. Agrega uno con «Nuevo movimiento».", page.Find(".empty").TextContent.Trim()));
        Assert.Equal("$ 0", Spaces(page.Find(".total").TextContent));
        Assert.Empty(page.FindAll(".day-group"));
    }

    [Theory]
    [InlineData(MemberRole.Member, "Para registrar movimientos, un administrador debe crear rubros en Categorías.")]
    [InlineData(MemberRole.Admin, "Para registrar movimientos, primero crea rubros en Categorías.")] // only admins can
    public void Without_an_active_rubro_nothing_can_be_added_and_the_screen_says_why(MemberRole role, string message)
    {
        Api.Answer("api/me", Member with { Role = role });
        Api.Answer(TreePath, new List<CategoryResponse> { Category("Hogar", Concept("Servicios", Gas)) });
        Api.Answer(MonthPath("2026-12"), new MovementMonthResponse(new(2026, 12, 1), 60_000m, [GasBill], []));

        var page = Open();

        Assert.Equal(message, page.Find(".empty").TextContent.Trim());
        Assert.True(page.Find(".add-movement").HasAttribute("disabled"));
        Assert.Equal(["Gas"], page.FindAll(".movement-rubro").Select(e => e.TextContent)); // old movements still show
    }

    [Fact]
    public void A_movement_in_a_rubro_not_in_the_tree_read_shows_as_unknown()
    {
        var unknown = Movement(Rubro("Nuevo"), new(2026, 12, 2), 1_000m, null, null, AnaId);
        Api.Answer(MonthPath("2026-12"), new MovementMonthResponse(new(2026, 12, 1), 1_000m, [unknown], []));

        var page = Open();

        Assert.Equal(["—"], page.FindAll(".movement-rubro").Select(e => e.TextContent));
        Assert.Equal([""], page.FindAll(".movement-where").Select(e => e.TextContent));
    }

    [Theory]
    [InlineData("movements and tree")] // nothing to log a movement with either (the month alone: offline, below)
    [InlineData("tree")]
    [InlineData("names")]
    public void Movements_that_cannot_be_loaded_offer_to_retry(string failing)
    {
        if (failing == "movements and tree")
        {
            Api.FailOnce(MonthPath("2026-12"), HttpStatusCode.InternalServerError);
        }

        Api.FailOnce(failing == "names" ? "api/members/names" : TreePath, HttpStatusCode.InternalServerError);
        var page = Navigate();
        page.WaitForAssertion(() => Assert.Contains("No se pudieron cargar los movimientos.", page.Markup, StringComparison.Ordinal));
        Assert.True(page.Find(".add-movement").HasAttribute("disabled"));

        page.FindAll("button").Single(b => b.TextContent.Trim() == "Reintentar").Click();

        page.WaitForAssertion(() => Assert.Equal(4, page.FindAll(".movement").Count));
    }

    [Fact]
    public void The_arrows_move_between_months_and_the_screen_reloads_with_the_refresh_button()
    {
        var page = Open();

        Arrow(page, "Mes anterior");
        page.WaitForAssertion(() => Assert.Equal("Noviembre de 2026", page.Find(".month").TextContent));
        Arrow(page, "Mes siguiente");
        page.WaitForAssertion(() => Assert.Equal("Diciembre de 2026", page.Find(".month").TextContent));
        page.Find("button[aria-label='Actualizar']").Click();

        page.WaitForAssertion(() => Assert.Equal([MonthPath("2026-12"), MonthPath("2026-11"), MonthPath("2026-12"), MonthPath("2026-12")], MonthsAsked()));
        Assert.Equal(4, Api.To(TreePath).Count());
    }

    [Fact]
    public void Este_mes_goes_straight_back_to_this_month_and_the_screen_follows_the_date_again()
    {
        Api.Answer(MonthPath("2026-11"), new MovementMonthResponse(new(2026, 11, 1), 0m, [], []));
        Api.Answer(MonthPath("2026-10"), new MovementMonthResponse(new(2026, 10, 1), 0m, [], []));
        var page = Open();
        Assert.Contains("idle", page.Find(".month-today").ClassList); // on this month

        Arrow(page, "Mes anterior");
        Arrow(page, "Mes anterior");
        page.WaitForAssertion(() => Assert.Equal("Octubre de 2026", page.Find(".month").TextContent));
        page.Find(".month-today").Click();

        page.WaitForAssertion(() => Assert.Equal("Diciembre de 2026", page.Find(".month").TextContent));
        var navigation = (Bunit.TestDoubles.BunitNavigationManager)Services.GetRequiredService<NavigationManager>();
        Assert.EndsWith("mes=2026-12", navigation.Uri, StringComparison.Ordinal);
        Assert.True(navigation.History.First().Options.ReplaceHistoryEntry); // as the arrows do
        Assert.True(Services.GetRequiredService<BudgetManager.Ui.Shell.ShownMonth>().Following);
        Assert.Contains("idle", page.Find(".month-today").ClassList);
    }

    [Fact]
    public void While_this_month_loads_the_arrows_move_from_it()
    {
        Api.Answer(MonthPath("2026-10"), new MovementMonthResponse(new(2026, 10, 1), 0m, [], []));
        Api.Answer(MonthPath("2026-11"), new MovementMonthResponse(new(2026, 11, 1), 0m, [], []));
        var page = Open();
        Arrow(page, "Mes anterior");
        Arrow(page, "Mes anterior");
        page.WaitForAssertion(() => Assert.Equal("Octubre de 2026", page.Find(".month").TextContent));
        var held = Api.Hold(MonthPath("2026-12"));

        page.Find(".month-today").Click(); // December on its way, October still shown
        Arrow(page, "Mes anterior");

        held.SetResult();
        page.WaitForAssertion(() => Assert.Equal("Noviembre de 2026", page.Find(".month").TextContent)); // one before December, not September
    }

    [Fact]
    public void A_month_that_cannot_be_loaded_shows_without_its_data_and_the_arrows_move_from_it()
    {
        var page = Open();
        Api.FailOnce(MonthPath("2026-11"), HttpStatusCode.InternalServerError);
        Api.Answer(MonthPath("2026-10"), new MovementMonthResponse(new(2026, 10, 1), 0m, [], []));

        Arrow(page, "Mes anterior");
        page.WaitForAssertion(() => Assert.Equal("Noviembre de 2026", page.Find(".month").TextContent));
        page.WaitForAssertion(() => page.Find(".month-failed")); // without its data (D6), not December's left behind
        Arrow(page, "Mes anterior");

        page.WaitForAssertion(() => Assert.Equal("Octubre de 2026", page.Find(".month").TextContent));
        Assert.Equal([MonthPath("2026-12"), MonthPath("2026-11"), MonthPath("2026-10")], MonthsAsked());
    }

    // ---- Filtering and searching (#91)

    [Fact]
    public void A_category_chip_shows_only_its_movements_and_their_total_and_stays_in_the_address()
    {
        var page = Open();
        Assert.Equal(["Todas", "Comida", "Hogar", "Ocio"], Chips(page));
        Assert.Equal("true", Chip(page, "Todas").GetAttribute("aria-pressed"));

        Chip(page, "Comida").Click();

        page.WaitForAssertion(() => Assert.Equal(["Supermercado", "Almuerzos", "Supermercado"], ListRubros(page)));
        Assert.Equal("Gastado en Comida: $ 63.000", Spaces(page.Find(".screen-subtitle").TextContent.Trim()));
        Assert.Equal(["$ 18.000", "$ 45.000"], page.FindAll(".day-total").Select(e => Spaces(e.TextContent))); // the day of the gas bill goes
        Assert.EndsWith($"categoria={Tree[0].Id}", Services.GetRequiredService<NavigationManager>().Uri, StringComparison.Ordinal);
        Arrow(page, "Mes anterior");
        page.WaitForAssertion(() => Assert.Equal("Noviembre de 2026", page.Find(".month").TextContent));
        Assert.Contains($"categoria={Tree[0].Id}", Services.GetRequiredService<NavigationManager>().Uri, StringComparison.Ordinal); // kept across months
        Assert.Equal("true", Chip(page, "Comida").GetAttribute("aria-pressed"));

        Chip(page, "Todas").Click();

        page.WaitForAssertion(() => Assert.DoesNotContain("categoria", Services.GetRequiredService<NavigationManager>().Uri, StringComparison.Ordinal));
    }

    [Fact]
    public void An_address_with_a_category_opens_on_it_and_an_unknown_one_shows_them_all()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/movements?mes=2026-12&categoria={Tree[1].Id}");
        var page = Render<Routes>();
        page.WaitForAssertion(() => Assert.Equal(["Gas"], ListRubros(page))); // Inicio's «Ver movimientos de Hogar»

        Services.GetRequiredService<NavigationManager>().NavigateTo($"/movements?mes=2026-12&categoria={Guid.CreateVersion7()}");

        page.WaitForAssertion(() => Assert.Equal(4, ListRows(page)));
        Assert.Equal("true", Chip(page, "Todas").GetAttribute("aria-pressed"));
    }

    [Fact]
    public void An_archived_category_filtered_by_has_its_chip_too()
    {
        var old = Category("Viejo", Concept("Cosas", Rubro("Varios"))) with { ArchivedAt = Now.AddDays(-3) };
        Api.Answer(TreePath, new List<CategoryResponse>(Tree) { old });
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/movements?mes=2026-12&categoria={old.Id}");

        var page = Render<Routes>();

        page.WaitForAssertion(() => Assert.Equal(["Todas", "Comida", "Hogar", "Ocio", "Viejo"], Chips(page))); // Inicio lists an archived one with a balance
        Assert.Equal("true", Chip(page, "Viejo").GetAttribute("aria-pressed"));
        Services.GetRequiredService<NavigationManager>().NavigateTo("/movements?mes=2026-12");
        page.WaitForAssertion(() => Assert.Equal(["Todas", "Comida", "Hogar", "Ocio"], Chips(page))); // not otherwise
    }

    [Fact]
    public void The_search_finds_movements_by_rubro_merchant_or_note_and_says_when_nothing_matches()
    {
        var page = Open();

        page.Find(".movement-search input").Input("exito");
        page.WaitForAssertion(() => Assert.Equal(["Supermercado", "Supermercado"], ListRubros(page))); // the merchant, accents ignored
        Assert.Equal("Gastado en lo encontrado: $ 40.000", Spaces(page.Find(".screen-subtitle").TextContent.Trim()));
        page.Find(".movement-search input").Input("luis");
        page.WaitForAssertion(() => Assert.Equal(["Almuerzos"], ListRubros(page))); // the note
        page.Find(".movement-search input").Input("xyz");

        page.WaitForAssertion(() => Assert.Equal("Ningún movimiento coincide.", page.Find(".empty").TextContent.Trim()));
    }

    [Fact]
    public void On_phones_the_search_opens_from_its_icon()
    {
        var page = Open();
        var toggle = page.Find(".movement-search-toggle");
        Assert.Equal("false", toggle.GetAttribute("aria-expanded"));
        Assert.DoesNotContain("search-open", page.Find(".movement-toolbar").ClassList);

        toggle.Click();

        page.WaitForAssertion(() => Assert.Contains("search-open", page.Find(".movement-toolbar").ClassList));
        Assert.Equal("true", page.Find(".movement-search-toggle").GetAttribute("aria-expanded"));
    }

    [Fact]
    public void A_search_with_text_stays_shown_on_phones_and_its_icon_closes_it()
    {
        var page = Open();
        page.Find(".movement-search input").Input("xyz"); // typed on a wide screen, where the field always shows
        page.WaitForAssertion(() => Assert.Contains("search-open", page.Find(".movement-toolbar").ClassList)); // turned to a phone: still in sight
        Assert.Equal("true", page.Find(".movement-search-toggle").GetAttribute("aria-expanded"));

        page.Find(".movement-search-toggle").Click();

        page.WaitForAssertion(() => Assert.Equal(4, ListRows(page)));
        Assert.DoesNotContain("search-open", page.Find(".movement-toolbar").ClassList);
    }

    [Fact]
    public void Closing_the_phone_search_clears_it()
    {
        var page = Open();
        page.Find(".movement-search-toggle").Click();
        page.Find(".movement-search input").Input("xyz");
        page.WaitForAssertion(() => Assert.Equal(0, ListRows(page)));

        page.Find(".movement-search-toggle").Click();

        page.WaitForAssertion(() => Assert.Equal(4, ListRows(page))); // nothing filters out of sight
        Assert.DoesNotContain("search-open", page.Find(".movement-toolbar").ClassList);
    }

    [Fact]
    public void Each_movement_is_tinted_with_its_category_s_colour_and_its_menu_says_what_it_acts_on()
    {
        Api.Answer(TreePath, new List<CategoryResponse> { Tree[0] with { Color = "#F49AC1" }, Tree[1], Tree[2] with { Color = "#000000" } });
        Api.Answer(MonthPath("2026-12"), new MovementMonthResponse(new(2026, 12, 1), 0m, [Movement(Tinto, new(2026, 12, 2), 3_000m, null, null, AnaId), Lunch], [])); // as they happened
        var page = Open();

        Assert.Equal(["--swatch: #F49AC1", null], page.FindAll(".movement .row-tile").Select(t => t.GetAttribute("style"))); // only a palette colour
        Assert.Equal(["A", "T"], page.FindAll(".movement .row-tile").Select(t => t.TextContent));
        page.FindAll("button[aria-label]").First(b => b.GetAttribute("aria-label")!.StartsWith("Acciones: Almuerzos", StringComparison.Ordinal)).Click();
        page.WaitForAssertion(() => Assert.Contains("Comida › Restaurantes · $ 23.000", Spaces(page.Find(".sheet-menu-what").TextContent), StringComparison.Ordinal));
    }

    // ---- Adding

    [Fact]
    public void A_new_movement_starts_today_as_a_purchase_and_is_added()
    {
        Api.Answer("api/movements", Lunch, "POST", HttpStatusCode.Created);
        var page = Open();

        page.Find(".add-movement").Click();
        page.WaitForAssertion(() => Assert.Equal("Domingo 13/12/2026", Day(page)));
        Assert.Equal(("", ""), (Input(page, "movement-rubro") ?? "", Input(page, "movement-amount")));
        Assert.Equal("true", page.FindAll(".mud-dialog .movement-day .chip").Single(c => c.TextContent == "Hoy").GetAttribute("aria-pressed"));
        Assert.True(Radio(page, "Compra").IsChecked);
        Assert.True(DialogButtonElement(page, "Agregar").HasAttribute("disabled"));
        PickRubro(page, "almu", "Almuerzos");
        Amount(page, "23000");
        page.WaitForAssertion(() => Assert.Contains("Se guardará: $ 23.000.", Spaces(page.Find(".mud-dialog .movement-amount").TextContent), StringComparison.Ordinal));
        page.Find(".mud-dialog .movement-merchant input").Input("Corrientazo");
        page.Find(".mud-dialog .movement-note input").Input("Con Luis");
        DialogButton(page, "Agregar");

        page.WaitForAssertion(() => Assert.Single(Api.To("api/movements", "POST")));
        var sent = Api.Body<MovementRequest>(Api.To("api/movements", "POST").Single());
        Assert.Equal(7, sent.Id!.Value.Version); // made by the app
        Assert.Equal(new MovementRequest(sent.Id, Almuerzos.Id, new(2026, 12, 13), 23_000m, "Corrientazo", "Con Luis"), sent);
        page.WaitForAssertion(() => Assert.Equal(2, MonthsAsked().Count)); // reloaded
        Assert.Empty(page.FindAll(".mud-dialog"));
        Assert.Contains("Movimiento agregado.", page.Markup, StringComparison.Ordinal);
    }

    // Ctrl+Enter, pressed in a field of the form (#162).
    private static void SaveKey(IRenderedComponent<Routes> page, string field, bool ctrl = true, bool shift = false, bool repeat = false) =>
        page.Find($".mud-dialog .{field} input").KeyDown(new KeyboardEventArgs { Key = "Enter", CtrlKey = ctrl, ShiftKey = shift, Repeat = repeat }); // the rest: CtrlEnterTests

    [Fact]
    public void Ctrl_enter_in_any_field_saves_the_new_movement_with_what_was_just_typed()
    {
        Api.Answer("api/movements", Lunch, "POST", HttpStatusCode.Created);
        var page = Open();
        page.Find(".add-movement").Click();
        PickRubro(page, "almu", "Almuerzos");
        Amount(page, "23000");
        page.Find(".mud-dialog .movement-note input").Input("Con Luis"); // typed, the field not left yet

        SaveKey(page, "movement-note");

        page.WaitForAssertion(() => Assert.Single(Api.To("api/movements", "POST")));
        var sent = Api.Body<MovementRequest>(Api.To("api/movements", "POST").Single());
        Assert.Equal(new MovementRequest(sent.Id, Almuerzos.Id, new(2026, 12, 13), 23_000m, null, "Con Luis"), sent);
        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".mud-dialog"))); // as «Agregar»: closed, not «Agregar otro»
        Assert.Contains("Movimiento agregado.", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void Ctrl_enter_saves_nothing_until_the_form_can_be_saved_nor_with_another_key_or_held()
    {
        Api.Answer("api/movements", Lunch, "POST", HttpStatusCode.Created);
        var page = Open();
        page.Find(".add-movement").Click();
        Amount(page, "23000");

        SaveKey(page, "movement-amount"); // no rubro yet

        PickRubro(page, "almu", "Almuerzos");
        SaveKey(page, "movement-amount", ctrl: false); // Enter alone
        SaveKey(page, "movement-amount", shift: true);
        SaveKey(page, "movement-amount", repeat: true);
        Assert.Empty(Api.To("api/movements", "POST"));
        Assert.Single(page.FindAll(".mud-dialog"));
        var save = DialogButtonElement(page, "Agregar");
        Assert.Equal(("Agregar (Ctrl+Enter)", "Control+Enter"), (save.GetAttribute("title"), save.GetAttribute("aria-keyshortcuts")));
    }

    [Fact]
    public void Ctrl_enter_saves_a_date_as_it_is_typed()
    {
        Api.Answer("api/movements", Lunch, "POST", HttpStatusCode.Created);
        var page = Open();
        page.Find(".add-movement").Click();
        PickRubro(page, "almu", "Almuerzos");
        Amount(page, "23000");
        Date(page, "05/12/2026");

        SaveKey(page, "movement-date");

        page.WaitForAssertion(() => Assert.Single(Api.To("api/movements", "POST")));
        Assert.Equal(new DateOnly(2026, 12, 5), Api.Body<MovementRequest>(Api.To("api/movements", "POST").Single()).OccurredOn);
    }

    [Fact]
    public void Ctrl_enter_saves_nothing_while_the_rubro_list_is_open()
    {
        var page = Open();
        page.Find(".add-movement").Click();
        PickRubro(page, "almu", "Almuerzos");
        Amount(page, "23000");
        Search(page, ""); // the arrow opens the list over the rubro picked: its own Enter picks from it
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll(".mud-popover-open .mud-list-item")));

        SaveKey(page, "movement-rubro");

        Assert.Empty(Api.To("api/movements", "POST"));
    }

    [Fact]
    public void Ctrl_enter_saves_nothing_while_the_date_is_half_typed()
    {
        var page = Open();
        page.Find(".add-movement").Click();
        PickRubro(page, "almu", "Almuerzos"); // the list closed
        Amount(page, "23000");
        Date(page, "05/12/20");
        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".mud-popover-open .mud-list-item")));

        SaveKey(page, "movement-date");

        Assert.Empty(Api.To("api/movements", "POST"));
    }

    [Fact]
    public void A_save_by_ctrl_enter_from_the_rubro_that_fails_closes_the_list_its_key_up_opened()
    {
        Api.Respond("api/movements", HttpStatusCode.InternalServerError, "POST");
        var answer = Api.Hold("api/movements", "POST");
        var page = Open();
        page.Find(".add-movement").Click();
        PickRubro(page, "almu", "Almuerzos");
        Amount(page, "23000");

        SaveKey(page, "movement-rubro");
        page.Find(".mud-dialog .movement-rubro input").KeyUp(new KeyboardEventArgs { Key = "Enter", CtrlKey = true }); // the list opens on it
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll(".mud-popover-open .mud-list-item")));
        answer.SetResult();

        page.WaitForAssertion(() => Assert.NotNull(page.Find(".mud-dialog .general-error")));
        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".mud-popover-open .mud-list-item")));
    }

    [Fact]
    public void A_second_ctrl_enter_while_saving_sends_nothing_more()
    {
        Api.Answer("api/movements", Lunch, "POST", HttpStatusCode.Created);
        var answer = Api.Hold("api/movements", "POST");
        var page = Open();
        page.Find(".add-movement").Click();
        PickRubro(page, "almu", "Almuerzos");
        Amount(page, "23000");

        SaveKey(page, "movement-amount");
        page.WaitForAssertion(() => Assert.Single(Api.To("api/movements", "POST")));
        SaveKey(page, "movement-amount");

        Assert.Single(Api.To("api/movements", "POST"));
        answer.SetResult();
        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".mud-dialog")));
        Assert.Single(Api.To("api/movements", "POST"));
    }

    [Fact]
    public void A_refund_is_typed_without_a_sign_and_sent_negative()
    {
        Api.Answer("api/movements", Refund, "POST", HttpStatusCode.Created);
        var page = Open();
        page.Find(".add-movement").Click();
        PickRubro(page, "super", "Supermercado");
        Radio(page, "Devolución").Click(); // before the amount: nothing to preview yet

        Amount(page, "5000,5");
        page.WaitForAssertion(() => Assert.Contains("Se guardará: -$ 5.000,50.", Spaces(page.Find(".mud-dialog .movement-amount").TextContent), StringComparison.Ordinal));
        DialogButton(page, "Agregar");

        page.WaitForAssertion(() => Assert.Single(Api.To("api/movements", "POST")));
        Assert.Equal(-5_000.5m, Api.Body<MovementRequest>(Api.To("api/movements", "POST").Single()).Amount);
    }

    [Theory]
    [InlineData("0", MovementLabels.AmountRule)]
    [InlineData("0,00", MovementLabels.AmountRule)]
    [InlineData("1000000000000", MovementLabels.AmountRule)]
    public void An_amount_that_breaks_the_rules_cant_be_saved(string typed, string message)
    {
        var page = Open();
        page.Find(".add-movement").Click();
        PickRubro(page, "super", "Supermercado");

        Amount(page, typed);

        page.WaitForAssertion(() => Assert.Contains(message, page.Find(".mud-dialog .movement-amount").TextContent, StringComparison.Ordinal));
        Assert.True(DialogButtonElement(page, "Agregar").HasAttribute("disabled"));
        Assert.True(DialogButtonElement(page, "Agregar otro").HasAttribute("disabled"));
    }

    [Fact]
    public void Signs_and_letters_typed_in_the_amount_are_dropped_and_its_dots_come_as_the_digits_do()
    {
        var page = Open();
        page.Find(".add-movement").Click();

        Amount(page, "-1250000a"); // the sign comes from «Devolución»

        page.WaitForAssertion(() => Assert.Equal("1.250.000", Input(page, "movement-amount")));
        Assert.Equal("decimal", page.Find(".mud-dialog .movement-amount input").GetAttribute("inputmode")); // the phone's number keyboard
    }

    [Fact]
    public void An_empty_amount_cant_be_saved_but_isnt_called_wrong()
    {
        var page = Open();
        page.Find(".add-movement").Click();
        PickRubro(page, "super", "Supermercado");
        Assert.Null(page.Find(".mud-dialog .movement-amount").QuerySelector(".mud-input-error"));
        Amount(page, "0");
        page.WaitForAssertion(() => Assert.NotNull(page.Find(".mud-dialog .movement-amount").QuerySelector(".mud-input-error")));

        Amount(page, ""); // cleared: empty, not wrong (the same in every amount field, AmountInput)

        page.WaitForAssertion(() => Assert.Null(page.Find(".mud-dialog .movement-amount").QuerySelector(".mud-input-error")));
        Assert.True(DialogButtonElement(page, "Agregar").HasAttribute("disabled"));
    }

    [Theory]
    [InlineData("", "Elige la fecha.")]
    [InlineData("31/02/2026", "Escribe la fecha como dd/mm/aaaa.")]
    [InlineData("14/12/2027", null)] // more than a year ahead
    public void A_date_that_cant_be_read_or_is_outside_the_window_cant_be_saved(string typed, string? message)
    {
        var page = Open();
        page.Find(".add-movement").Click();
        PickRubro(page, "super", "Supermercado");
        Amount(page, "100");

        Date(page, typed);

        page.WaitForAssertion(() => Assert.Contains(message ?? RuleTexts.Date, page.Find(".mud-dialog .movement-date").TextContent, StringComparison.Ordinal));
        Assert.True(DialogButtonElement(page, "Agregar").HasAttribute("disabled"));
    }

    [Fact]
    public void The_rubro_is_found_by_its_concept_or_category_ignoring_case_and_accents()
    {
        var page = Open();
        page.Find(".add-movement").Click();

        Search(page, "CAFE");
        page.WaitForAssertion(() => Assert.Equal(["Tinto"], RubroOptions(page)));
        Assert.Equal(["Ocio › Café"], Groups(page)); // under their category › concept
        Search(page, "comida merc");
        page.WaitForAssertion(() => Assert.Equal(["Supermercado", "Plaza"], RubroOptions(page)));
        Assert.Equal(["Comida › Mercado"], Groups(page)); // one heading for the two
        Search(page, "xyz");

        page.WaitForAssertion(() => Assert.Contains("Ningún rubro coincide.", page.Markup, StringComparison.Ordinal));
    }

    [Fact]
    public void Recientes_are_the_member_s_last_rubros_still_active_and_one_tap_picks_it()
    {
        Api.Answer(MonthPath("2026-12"), new MovementMonthResponse(new(2026, 12, 1), 0m, [], [Tinto.Id, Gas.Id, Plaza.Id]));
        var page = Open();
        page.Find(".add-movement").Click();

        page.WaitForAssertion(() => Assert.Equal(["Tinto", "Plaza"], page.FindAll(".mud-dialog .movement-recent .chip").Select(c => c.TextContent))); // Gas is archived
        page.FindAll(".mud-dialog .movement-recent .chip")[1].Click();

        page.WaitForAssertion(() => Assert.Equal("Plaza", Input(page, "movement-rubro")));
        Assert.Contains("Comida › Mercado", page.Find(".mud-dialog .movement-rubro").TextContent, StringComparison.Ordinal); // its path under it
        Assert.Equal("true", page.FindAll(".mud-dialog .movement-recent .chip")[1].GetAttribute("aria-pressed"));
    }

    [Fact]
    public void An_edit_offers_no_recientes()
    {
        Api.Answer(MonthPath("2026-12"), new MovementMonthResponse(new(2026, 12, 1), 0m, [Lunch], [Tinto.Id]));
        var page = Open();

        Action(page, "Almuerzos · 13 dic · $ 23.000", "Editar");

        page.WaitForAssertion(() => page.Find(".mud-dialog .movement-rubro"));
        Assert.Empty(page.FindAll(".mud-dialog .movement-recent"));
    }

    [Fact]
    public void The_day_is_picked_with_hoy_ayer_or_another_date()
    {
        Api.Answer("api/movements", Lunch, "POST", HttpStatusCode.Created);
        var page = Open();
        page.Find(".add-movement").Click();
        page.WaitForAssertion(() => Assert.Equal("Domingo 13/12/2026", Day(page)));
        Assert.Empty(page.FindAll(".mud-dialog .movement-date")); // no date field until «Otra fecha»

        DayChip(page, "Ayer").Click();
        page.WaitForAssertion(() => Assert.Equal("Sábado 12/12/2026", Day(page)));
        Assert.Equal("true", DayChip(page, "Ayer").GetAttribute("aria-pressed"));
        DayChip(page, "Hoy").Click();
        page.WaitForAssertion(() => Assert.Equal("Domingo 13/12/2026", Day(page)));
        DayChip(page, "Otra fecha").Click();
        page.WaitForAssertion(() => page.Find(".mud-dialog .movement-date input"));
        Date(page, "3/12/2026");
        page.WaitForAssertion(() => Assert.Equal("Jueves 03/12/2026", Day(page)));
        PickRubro(page, "almu", "Almuerzos");
        Amount(page, "23000");
        DialogButton(page, "Agregar");

        page.WaitForAssertion(() => Assert.Single(Api.To("api/movements", "POST")));
        Assert.Equal(new DateOnly(2026, 12, 3), Api.Body<MovementRequest>(Api.To("api/movements", "POST").Single()).OccurredOn);
    }

    [Fact]
    public void A_new_movement_on_a_past_month_starts_on_its_first_day_as_another_date()
    {
        var page = Open();
        Arrow(page, "Mes anterior");
        page.WaitForAssertion(() => Assert.Equal("Noviembre de 2026", page.Find(".month").TextContent));

        page.Find(".add-movement").Click();

        page.WaitForAssertion(() => Assert.Equal("Domingo 01/11/2026", Day(page)));
        Assert.Equal("true", DayChip(page, "Otra fecha").GetAttribute("aria-pressed"));
        Assert.NotEmpty(page.FindAll(".mud-dialog .movement-date"));
    }

    [Fact]
    public void A_new_movement_is_offered_only_active_rubros_in_the_familys_order()
    {
        var page = Open();
        page.Find(".add-movement").Click();

        Search(page, "");

        page.WaitForAssertion(() => Assert.Equal(["Supermercado", "Plaza", "Almuerzos", "Energía", "Tinto"], RubroOptions(page)));
    }

    [Fact]
    public void Agregar_otro_saves_and_opens_an_empty_form_for_the_next_on_the_same_day()
    {
        Api.Answer("api/movements", Groceries, "POST", HttpStatusCode.Created);
        var page = Open();
        page.Find(".add-movement").Click();
        Date(page, "1/12/2026");
        PickRubro(page, "super", "Supermercado");
        Amount(page, "45000");
        Radio(page, "Devolución").Click();
        page.Find(".mud-dialog .movement-merchant input").Input("Éxito");

        DialogButton(page, "Agregar otro");

        page.WaitForAssertion(() => Assert.Equal(2, MonthsAsked().Count)); // the list behind shows it
        Assert.Contains("Movimiento agregado.", page.Markup, StringComparison.Ordinal);
        page.WaitForAssertion(() => Assert.Equal("", Input(page, "movement-rubro") ?? ""));
        Assert.Equal(("Martes 01/12/2026", "", ""), (Day(page), Input(page, "movement-amount") ?? "", Input(page, "movement-merchant") ?? ""));
        Assert.True(Radio(page, "Compra").IsChecked);
        Assert.Null(page.Find(".mud-dialog .movement-amount").QuerySelector(".mud-input-error")); // empty again, not wrong
        PickRubro(page, "plaza", "Plaza");
        Amount(page, "12000");
        DialogButton(page, "Agregar");

        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".mud-dialog")));
        var sent = Api.To("api/movements", "POST").Select(Api.Body<MovementRequest>).ToList();
        Assert.Equal([(Supermercado.Id, -45_000m, "Éxito"), (Plaza.Id, 12_000m, (string?)null)], sent.Select(s => (s.RubroId!.Value, s.Amount!.Value, s.Merchant)));
        Assert.NotEqual(sent[0].Id, sent[1].Id); // a new movement, not a retry
        Assert.All(sent, s => Assert.Equal(new DateOnly(2026, 12, 1), s.OccurredOn));
    }

    [Fact]
    public void Agregar_otro_in_another_month_moves_the_list_there()
    {
        Api.Answer("api/movements", Groceries, "POST", HttpStatusCode.Created);
        var page = Open();
        page.Find(".add-movement").Click();
        Date(page, "30/11/2026");
        PickRubro(page, "super", "Supermercado");
        Amount(page, "45000");

        DialogButton(page, "Agregar otro");

        page.WaitForAssertion(() => Assert.Equal("Noviembre de 2026", page.Find(".month").TextContent));
        Assert.Single(page.FindAll(".mud-dialog"));
    }

    [Fact]
    public void After_agregar_otro_the_next_dialog_opens_at_once_and_the_list_reloads_behind_it()
    {
        Api.Answer("api/movements", Groceries, "POST", HttpStatusCode.Created);
        var page = Open();
        var november = Api.Hold(MonthPath("2026-11"));
        page.Find(".add-movement").Click();
        Date(page, "30/11/2026");
        PickRubro(page, "super", "Supermercado");
        Amount(page, "45000");

        DialogButton(page, "Agregar otro");

        page.WaitForAssertion(() => Assert.Equal("", Input(page, "movement-rubro") ?? "")); // the next dialog, while the list still loads
        Assert.Single(page.FindAll(".mud-dialog"));
        Assert.Equal("Diciembre de 2026", page.Find(".month").TextContent);
        november.SetResult();
        page.WaitForAssertion(() => Assert.Equal("Noviembre de 2026", page.Find(".month").TextContent));
        Assert.Single(page.FindAll(".mud-dialog"));
    }

    [Fact]
    public void Closing_the_list_keeps_what_was_typed_so_the_old_rubro_isnt_saved_by_mistake()
    {
        var page = Open();
        Action(page, "Supermercado · 13 dic · -$ 5.000,50", "Editar");
        page.WaitForAssertion(() => Assert.Equal("Supermercado", Input(page, "movement-rubro")));
        Search(page, "plaza");
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll(".mud-popover-open .mud-list-item")));

        page.Find(".mud-overlay[data-modeless-ignore-element-id]").Click(); // a tap away (e.g. on Guardar) closes the list first
        page.Find(".mud-dialog .movement-rubro input").KeyUp(new Microsoft.AspNetCore.Components.Web.KeyboardEventArgs { Key = "Escape" });
        page.Find(".mud-dialog .movement-rubro input").Blur();

        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".mud-popover-open .mud-list-item")));
        Assert.Equal("plaza", Input(page, "movement-rubro"));
        Assert.Contains("Elige un rubro de la lista.", page.Find(".mud-dialog .movement-rubro").TextContent, StringComparison.Ordinal);
        Assert.True(DialogButtonElement(page, "Guardar").HasAttribute("disabled"));
    }

    [Fact]
    public void In_another_month_a_new_movement_starts_on_its_first_day()
    {
        var page = Open();
        Arrow(page, "Mes anterior");
        page.WaitForAssertion(() => Assert.Equal("Noviembre de 2026", page.Find(".month").TextContent));

        page.Find(".add-movement").Click();

        page.WaitForAssertion(() => Assert.Equal("Domingo 01/11/2026", Day(page)));
    }

    [Fact]
    public void A_save_that_gets_no_answer_is_sent_again_with_the_same_id_and_a_close_shows_its_month()
    {
        Api.TimesOut("api/movements", "POST");
        var page = Open();
        page.Find(".add-movement").Click();
        Date(page, "30/11/2026");
        PickRubro(page, "super", "Supermercado");
        Amount(page, "45000");

        DialogButton(page, "Agregar");
        page.WaitForAssertion(() => Assert.Contains("No se pudo agregar el movimiento. Inténtalo de nuevo.", page.Find(".mud-dialog .general-error").TextContent, StringComparison.Ordinal));
        DialogButton(page, "Agregar");
        page.WaitForAssertion(() => Assert.Equal(2, Api.To("api/movements", "POST").Count()));
        DialogButton(page, "Cancelar");

        page.WaitForAssertion(() => Assert.Equal("Noviembre de 2026", page.Find(".month").TextContent)); // where it may have been saved
        var ids = Api.To("api/movements", "POST").Select(r => Api.Body<MovementRequest>(r).Id).ToList();
        Assert.Equal(ids[0], ids[1]);
        Assert.DoesNotContain("Movimiento agregado.", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void Agregar_otro_sent_again_after_no_answer_keeps_its_id_and_the_next_form_starts_afresh()
    {
        Api.Respond("api/movements", HttpStatusCode.InternalServerError, "POST");
        var page = Open();
        page.Find(".add-movement").Click();
        PickRubro(page, "super", "Supermercado");
        Amount(page, "45000");
        DialogButton(page, "Agregar otro");
        page.WaitForAssertion(() => page.Find(".mud-dialog .general-error"));
        Api.Answer("api/movements", Groceries, "POST"); // the retry finds it saved
        DialogButton(page, "Agregar otro");
        page.WaitForAssertion(() => Assert.Equal("", Input(page, "movement-rubro") ?? "")); // the next movement's form
        PickRubro(page, "plaza", "Plaza");
        Amount(page, "12000");
        Date(page, "30/11/2026");
        DialogButton(page, "Agregar");
        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".mud-dialog")));

        var ids = Api.To("api/movements", "POST").Select(r => Api.Body<MovementRequest>(r).Id).ToList();
        Assert.Equal(3, ids.Count);
        Assert.Equal(ids[0], ids[1]); // the same movement, sent again
        Assert.NotEqual(ids[1], ids[2]); // the next one
        page.WaitForAssertion(() => Assert.Equal("Noviembre de 2026", page.Find(".month").TextContent));
    }

    [Fact]
    public void A_save_without_an_answer_in_an_earlier_form_doesnt_pick_the_month_of_the_next()
    {
        Api.TimesOut("api/movements", "POST");
        var page = Open();
        page.Find(".add-movement").Click();
        Date(page, "30/11/2026");
        PickRubro(page, "super", "Supermercado");
        Amount(page, "45000");
        DialogButton(page, "Agregar otro");
        page.WaitForAssertion(() => page.Find(".mud-dialog .general-error"));
        Api.Answer("api/movements", Groceries, "POST");
        Date(page, "1/12/2026");
        DialogButton(page, "Agregar otro"); // saved on 1 December: the next form opens
        page.WaitForAssertion(() => Assert.Equal("", Input(page, "movement-rubro") ?? ""));

        DialogButton(page, "Cancelar");

        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".mud-dialog")));
        Assert.Equal("Diciembre de 2026", page.Find(".month").TextContent); // not November
    }

    [Fact]
    public void While_it_saves_the_dialog_stays_open_until_the_answer()
    {
        var release = Api.Hold("api/movements", "POST");
        Api.Answer("api/movements", Lunch, "POST", HttpStatusCode.Created);
        var page = Open();
        page.Find(".add-movement").Click();
        PickRubro(page, "almu", "Almuerzos");
        Amount(page, "23000");

        DialogButton(page, "Agregar");
        page.WaitForAssertion(() => Assert.True(DialogButtonElement(page, "Agregar").HasAttribute("disabled")));
        page.Find(".mud-overlay-dialog").Click();
        Assert.Single(page.FindAll(".mud-dialog"));
        release.SetResult();

        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".mud-dialog")));
    }

    [Fact]
    public void A_save_changed_after_one_that_failed_closes_and_says_it_was_saved()
    {
        Api.Raw("api/movements", HttpStatusCode.Conflict, FakeApi.Problem("id"), "POST");
        var page = Open();
        page.Find(".add-movement").Click();
        PickRubro(page, "almu", "Almuerzos");
        Amount(page, "23000");

        DialogButton(page, "Agregar");

        page.WaitForAssertion(() => Assert.Contains("Este movimiento ya se había guardado, sin tus últimos cambios.", page.Markup, StringComparison.Ordinal));
        Assert.Empty(page.FindAll(".mud-dialog"));
    }

    [Fact]
    public void A_movement_deleted_while_its_save_was_retried_closes_and_says_so()
    {
        Api.Raw("api/movements", HttpStatusCode.Conflict, FakeApi.Problem(), "POST");
        var page = Open();
        page.Find(".add-movement").Click();
        PickRubro(page, "almu", "Almuerzos");
        Amount(page, "23000");

        DialogButton(page, "Agregar");

        page.WaitForAssertion(() => Assert.Contains("El movimiento se eliminó mientras se guardaba.", page.Markup, StringComparison.Ordinal));
        Assert.Empty(page.FindAll(".mud-dialog"));
        page.WaitForAssertion(() => Assert.Equal(2, MonthsAsked().Count));
    }

    [Fact]
    public void A_rubro_archived_meanwhile_is_refused_and_drops_out_of_the_choices()
    {
        Api.Raw("api/movements", HttpStatusCode.Conflict, FakeApi.Problem("rubroId"), "POST");
        var page = Open();
        page.Find(".add-movement").Click();
        PickRubro(page, "almu", "Almuerzos");
        Amount(page, "23000");
        Api.Answer(TreePath, new List<CategoryResponse> { Category("Comida", Concept("Restaurantes", Almuerzos with { ArchivedAt = Now }), Concept("Mercado", Plaza)) });

        DialogButton(page, "Agregar");

        page.WaitForAssertion(() => Assert.Contains("Ese rubro se archivó mientras tanto: elige otro.", page.Find(".mud-dialog .movement-rubro").TextContent, StringComparison.Ordinal));
        page.WaitForAssertion(() => Assert.Equal(2, MonthsAsked().Count)); // reloaded behind the dialog
        Assert.True(DialogButtonElement(page, "Agregar").HasAttribute("disabled"));
        PickRubro(page, "", "Plaza");
        page.WaitForAssertion(() => Assert.DoesNotContain("se archivó", page.Find(".mud-dialog .movement-rubro").TextContent, StringComparison.Ordinal));
        Assert.False(DialogButtonElement(page, "Agregar").HasAttribute("disabled"));
    }

    [Fact]
    public void A_rubro_archived_while_the_dialog_is_open_is_asked_for_again()
    {
        var page = Open();
        page.Find(".add-movement").Click();
        PickRubro(page, "almu", "Almuerzos");
        Amount(page, "23000");
        Api.Answer(TreePath, new List<CategoryResponse> { Category("Comida", Concept("Restaurantes", Almuerzos with { ArchivedAt = Now })) });

        page.InvokeAsync(() => Services.GetRequiredService<AppFocus>().OnReturned()); // back from another app: the page reloads
        page.WaitForAssertion(() => Assert.Equal(2, MonthsAsked().Count));
        Amount(page, "23001"); // the dialog redraws

        page.WaitForAssertion(() => Assert.Contains("Elige un rubro activo.", page.Find(".mud-dialog .movement-rubro").TextContent, StringComparison.Ordinal));
        Assert.True(DialogButtonElement(page, "Agregar").HasAttribute("disabled"));
    }

    [Theory]
    [InlineData("amount", "movement-amount")]
    [InlineData("occurredOn", "movement-date")]
    [InlineData("merchant", "movement-merchant")]
    [InlineData("note", "movement-note")]
    public void A_value_the_server_refuses_is_shown_at_its_field_until_it_changes(string field, string css)
    {
        var message = field switch
        {
            "amount" => MovementLabels.AmountRule,
            "occurredOn" => RuleTexts.Date,
            "merchant" => MovementLabels.MerchantRule,
            _ => RuleTexts.Note,
        };
        Api.Raw("api/movements", HttpStatusCode.BadRequest, FakeApi.Problem(field), "POST");
        var page = Open();
        page.Find(".add-movement").Click();
        PickRubro(page, "almu", "Almuerzos");
        Amount(page, "23000");

        DialogButton(page, "Agregar");
        page.WaitForAssertion(() => Assert.Contains(message, page.Find($".mud-dialog .{css}").TextContent, StringComparison.Ordinal));
        Assert.Single(MonthsAsked()); // nothing changed meanwhile
        switch (field)
        {
            case "amount":
                Amount(page, "23001");
                break;
            case "occurredOn":
                Date(page, "12/12/2026");
                break;
            default:
                page.Find($".mud-dialog .{css} input").Input("Otro texto");
                break;
        }

        page.WaitForAssertion(() => Assert.Null(page.Find($".mud-dialog .{css}").QuerySelector(".mud-input-error")));
    }

    [Fact]
    public void A_refused_amount_goes_once_purchase_or_refund_changes()
    {
        Api.Raw("api/movements", HttpStatusCode.BadRequest, FakeApi.Problem("amount"), "POST");
        var page = Open();
        page.Find(".add-movement").Click();
        PickRubro(page, "almu", "Almuerzos");
        Amount(page, "23000");
        DialogButton(page, "Agregar");
        page.WaitForAssertion(() => Assert.NotNull(page.Find(".mud-dialog .movement-amount").QuerySelector(".mud-input-error")));

        Radio(page, "Devolución").Click();

        page.WaitForAssertion(() => Assert.Null(page.Find(".mud-dialog .movement-amount").QuerySelector(".mud-input-error")));
    }

    [Fact]
    public void Cancelling_sends_nothing_and_reloads()
    {
        var page = Open();
        page.Find(".add-movement").Click();

        DialogButton(page, "Cancelar");

        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".mud-dialog")));
        Assert.Empty(Api.To("api/movements", "POST"));
        page.WaitForAssertion(() => Assert.Equal(2, MonthsAsked().Count));
    }

    // ---- Editing

    [Fact]
    public void Editing_shows_the_movement_and_who_logged_it_and_saves_every_value()
    {
        Api.Respond($"api/movements/{Refund.Id}", HttpStatusCode.NoContent, "PUT");
        var page = Open();

        Action(page, "Supermercado · 13 dic · -$ 5.000,50", "Editar");
        page.WaitForAssertion(() => Assert.Equal("Supermercado", Input(page, "movement-rubro")));
        Assert.Equal(("5.000,5", "Domingo 13/12/2026", "Éxito"), (Input(page, "movement-amount"), Day(page), Input(page, "movement-merchant")));
        Assert.True(Radio(page, "Devolución").IsChecked);
        Assert.Equal("Lo registró Ana.", page.Find(".mud-dialog .recorded-by").TextContent);
        Assert.DoesNotContain(page.FindAll(".mud-dialog button"), b => b.TextContent.Trim() == "Agregar otro");
        PickRubro(page, "plaza", "Plaza");
        Radio(page, "Compra").Click();
        page.Find(".mud-dialog .movement-note input").Input("Corregido");
        Assert.Equal("Guardar (Ctrl+Enter)", DialogButtonElement(page, "Guardar").GetAttribute("title"));
        SaveKey(page, "movement-note"); // as «Guardar» (#162)

        page.WaitForAssertion(() => Assert.Single(Api.To($"api/movements/{Refund.Id}", "PUT")));
        Assert.Equal(new MovementRequest(null, Plaza.Id, new(2026, 12, 13), 5_000.5m, "Éxito", "Corregido"), Api.Body<MovementRequest>(Api.To($"api/movements/{Refund.Id}", "PUT").Single()));
        page.WaitForAssertion(() => Assert.Equal(2, MonthsAsked().Count));
        Assert.DoesNotContain("Movimiento agregado.", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void A_movement_may_keep_a_rubro_archived_since()
    {
        Api.Respond($"api/movements/{GasBill.Id}", HttpStatusCode.NoContent, "PUT");
        var page = Open();

        Action(page, "Gas · 5 dic · $ 60.000", "Editar");
        page.WaitForAssertion(() => Assert.Equal("Gas (archivado)", Input(page, "movement-rubro")));
        Search(page, "");
        page.WaitForAssertion(() => Assert.Contains("Gas (archivado)", RubroOptions(page)));
        page.Find(".mud-dialog .movement-amount input").Input("61000");
        DialogButton(page, "Guardar");

        page.WaitForAssertion(() => Assert.Single(Api.To($"api/movements/{GasBill.Id}", "PUT")));
        Assert.Equal(Gas.Id, Api.Body<MovementRequest>(Api.To($"api/movements/{GasBill.Id}", "PUT").Single()).RubroId);
    }

    [Fact]
    public void A_rubro_typed_but_not_picked_from_the_list_cant_be_saved()
    {
        var page = Open();
        Action(page, "Supermercado · 13 dic · -$ 5.000,50", "Editar");
        page.WaitForAssertion(() => Assert.Equal("Supermercado", Input(page, "movement-rubro")));

        Search(page, "plaza"); // listed, but not picked

        page.WaitForAssertion(() => Assert.Contains("Elige un rubro de la lista.", page.Find(".mud-dialog .movement-rubro").TextContent, StringComparison.Ordinal));
        Assert.True(DialogButtonElement(page, "Guardar").HasAttribute("disabled"));
        page.FindAll(".mud-popover-open .mud-list-item").Single(i => Name(i) == "Plaza").Click();
        page.WaitForAssertion(() => Assert.False(DialogButtonElement(page, "Guardar").HasAttribute("disabled")));
        Assert.DoesNotContain("Elige un rubro de la lista.", page.Find(".mud-dialog .movement-rubro").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void A_movement_moved_to_another_month_is_shown_there()
    {
        Api.Respond($"api/movements/{Lunch.Id}", HttpStatusCode.NoContent, "PUT");
        var page = Open();

        Action(page, "Almuerzos · 13 dic · $ 23.000", "Editar");
        Date(page, "30/11/2026");
        DialogButton(page, "Guardar");

        page.WaitForAssertion(() => Assert.Equal("Noviembre de 2026", page.Find(".month").TextContent));
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, Refusal.Gone)]
    [InlineData(HttpStatusCode.Forbidden, "No puedes cambiar los movimientos.")]
    public void A_save_refused_because_the_movement_is_gone_or_not_allowed_closes_and_says_so(HttpStatusCode status, string message)
    {
        Api.Respond($"api/movements/{Lunch.Id}", status, "PUT");
        var page = Open();

        Action(page, "Almuerzos · 13 dic · $ 23.000", "Editar");
        DialogButton(page, "Guardar");

        page.WaitForAssertion(() => Assert.Contains(message, page.Markup, StringComparison.Ordinal));
        Assert.Empty(page.FindAll(".mud-dialog"));
        page.WaitForAssertion(() => Assert.Equal(2, MonthsAsked().Count));
    }

    // ---- Deleting

    [Fact]
    public void A_delete_asks_nothing_and_is_sent_only_once_deshacer_has_gone()
    {
        Api.Respond($"api/movements/{Lunch.Id}", HttpStatusCode.NoContent, "DELETE");
        var page = Open();

        Action(page, "Almuerzos · 13 dic · $ 23.000", "Eliminar");

        page.WaitForAssertion(() => Assert.Equal(3, ListRows(page))); // gone from the list at once
        Assert.Empty(page.FindAll(".mud-dialog")); // no question
        Assert.Contains("Movimiento eliminado: Almuerzos · 13 dic · $ 23.000.", Spaces(page.Markup), StringComparison.Ordinal);
        Clock.Advance(TimeSpan.FromSeconds(5.9));
        Assert.Empty(Api.To($"api/movements/{Lunch.Id}", "DELETE")); // not yet
        Assert.Equal(1, UndoButtons(page));
        Clock.Advance(TimeSpan.FromSeconds(0.1));
        page.WaitForAssertion(() => Assert.Single(Api.To($"api/movements/{Lunch.Id}", "DELETE")));
        page.WaitForAssertion(() => Assert.Equal(2, MonthsAsked().Count));
        page.WaitForAssertion(() => Assert.Equal(0, UndoButtons(page))); // sent: it can't be undone, so «Deshacer» goes
    }

    [Fact]
    public void Deleting_the_month_s_only_movement_says_the_month_has_none()
    {
        Api.Answer(MonthPath("2026-12"), new MovementMonthResponse(new(2026, 12, 1), 23_000m, [Lunch], []));
        var page = Open();

        Action(page, "Almuerzos · 13 dic · $ 23.000", "Eliminar");

        page.WaitForAssertion(() => Assert.StartsWith("No hay movimientos en este mes.", page.Find(".empty").TextContent.Trim(), StringComparison.Ordinal)); // nothing was filtered out
    }

    [Fact]
    public void Two_alike_deleted_each_get_their_own_deshacer()
    {
        var twin = Lunch with { Id = Guid.CreateVersion7() };
        Api.Answer(MonthPath("2026-12"), new MovementMonthResponse(new(2026, 12, 1), 46_000m, [Lunch, twin], []));
        var page = Open();

        page.FindAll("button[aria-label]").First(b => Spaces(b.GetAttribute("aria-label")!) == "Acciones: Almuerzos · 13 dic · $ 23.000").Click(); // the two read alike
        page.WaitForAssertion(() => MenuItem(page, "Eliminar").Click());
        page.WaitForAssertion(() => Assert.Equal(1, ListRows(page)));
        Action(page, "Almuerzos · 13 dic · $ 23.000", "Eliminar");

        page.WaitForAssertion(() => Assert.Equal(2, UndoButtons(page)));
    }

    [Fact]
    public void A_delete_whose_time_ends_while_another_is_sent_is_sent_after_it()
    {
        Api.Respond($"api/movements/{GasBill.Id}", HttpStatusCode.NoContent, "DELETE");
        var lunch = Api.Hold($"api/movements/{Lunch.Id}", "DELETE");
        var page = Open();

        Action(page, "Almuerzos · 13 dic · $ 23.000", "Eliminar");
        Clock.Advance(TimeSpan.FromSeconds(1));
        Action(page, "Gas · 5 dic · $ 60.000", "Eliminar");
        Clock.Advance(TimeSpan.FromSeconds(5));
        page.WaitForAssertion(() => Assert.Single(Api.To($"api/movements/{Lunch.Id}", "DELETE"))); // being sent, held
        Clock.Advance(TimeSpan.FromSeconds(1)); // the gas bill's time ends meanwhile: it waits its turn
        Assert.Empty(Api.To($"api/movements/{GasBill.Id}", "DELETE"));
        page.WaitForAssertion(() => Assert.Equal(0, UndoButtons(page))); // its time is up: no more «Deshacer»
        Assert.Equal(2, ListRows(page)); // and it stays out of the list

        lunch.SetResult();

        page.WaitForAssertion(() => Assert.Single(Api.To($"api/movements/{GasBill.Id}", "DELETE")));
    }

    [Fact]
    public async Task A_delete_whose_time_is_up_is_sent_even_after_leaving_the_screen()
    {
        Api.Respond($"api/movements/{GasBill.Id}", HttpStatusCode.NoContent, "DELETE");
        var lunch = Api.Hold($"api/movements/{Lunch.Id}", "DELETE");
        var page = Open();
        Action(page, "Almuerzos · 13 dic · $ 23.000", "Eliminar");
        Action(page, "Gas · 5 dic · $ 60.000", "Eliminar");
        Clock.Advance(PageUndo); // both can't be undone any more: the lunch is being sent, the gas bill waits its turn
        page.WaitForAssertion(() => Assert.Single(Api.To($"api/movements/{Lunch.Id}", "DELETE")));

        Services.GetRequiredService<NavigationManager>().NavigateTo("/");
        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".movement-toolbar")));
        lunch.SetResult();

        // The screen is gone, so nothing renders to check again on: wait for the sends themselves.
        for (var wait = Stopwatch.StartNew(); !Api.To($"api/movements/{GasBill.Id}", "DELETE").Any() && wait.Elapsed < DefaultWaitTimeout;)
        {
            await Task.Delay(10, Xunit.TestContext.Current.CancellationToken);
        }

        Assert.Single(Api.To($"api/movements/{GasBill.Id}", "DELETE"));
    }

    [Fact]
    public async Task Deshacer_keeps_the_movement_and_sends_nothing()
    {
        var page = Open();
        Action(page, "Almuerzos · 13 dic · $ 23.000", "Eliminar");
        page.WaitForAssertion(() => Assert.Equal(3, ListRows(page)));

        page.WaitForAssertion(() => page.FindAll("button").Single(b => b.TextContent.Trim() == "Deshacer").Click());

        page.WaitForAssertion(() => Assert.Equal(4, ListRows(page))); // back
        Clock.Advance(TimeSpan.FromSeconds(10));
        await page.InvokeAsync(() => { }); // what the clock let run, has run
        Assert.Empty(Api.To($"api/movements/{Lunch.Id}", "DELETE"));
    }

    [Fact]
    public async Task Leaving_the_screen_before_deshacer_has_gone_keeps_the_movement()
    {
        var page = Open();
        Action(page, "Almuerzos · 13 dic · $ 23.000", "Eliminar");
        page.WaitForAssertion(() => Assert.Equal(3, ListRows(page)));

        Services.GetRequiredService<NavigationManager>().NavigateTo("/");
        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".movement-toolbar")));
        page.WaitForAssertion(() => Assert.Equal(0, UndoButtons(page))); // its «Deshacer» doesn't follow to the next screen
        Clock.Advance(TimeSpan.FromSeconds(10));
        await page.InvokeAsync(() => { }); // what the clock let run, has run

        Assert.Empty(Api.To($"api/movements/{Lunch.Id}", "DELETE"));
    }

    [Fact]
    public void A_movement_already_gone_counts_as_deleted()
    {
        Api.Respond($"api/movements/{Lunch.Id}", HttpStatusCode.NotFound, "DELETE");
        var page = Open();

        Action(page, "Almuerzos · 13 dic · $ 23.000", "Eliminar");
        Clock.Advance(PageUndo);

        page.WaitForAssertion(() => Assert.Equal(2, MonthsAsked().Count));
        Assert.DoesNotContain(Refusal.Gone, page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void A_delete_that_fails_says_to_try_again_and_the_movement_comes_back()
    {
        Api.Respond($"api/movements/{Lunch.Id}", HttpStatusCode.InternalServerError, "DELETE");
        var page = Open();

        Action(page, "Almuerzos · 13 dic · $ 23.000", "Eliminar");
        Clock.Advance(PageUndo);

        page.WaitForAssertion(() => Assert.Contains("No se pudo eliminar el movimiento. Inténtalo de nuevo.", page.Markup, StringComparison.Ordinal));
        page.WaitForAssertion(() => Assert.Equal(4, ListRows(page)));
    }

    private static readonly TimeSpan PageUndo = PendingDeletes.UndoTime;

    private static int UndoButtons(IRenderedComponent<Routes> page) => page.FindAll("button").Count(b => b.TextContent.Trim() == "Deshacer");

    // ---- Helpers

    private static RubroResponse Rubro(string name) => new(Guid.CreateVersion7(), Guid.Empty, name, null);

    private static ConceptResponse Concept(string name, params RubroResponse[] rubros) => new(Guid.CreateVersion7(), Guid.Empty, name, null, rubros);

    private static CategoryResponse Category(string name, params ConceptResponse[] concepts) => new(Guid.CreateVersion7(), name, 0m, null, concepts, "#5BD46A", CategoryKind.Spending);

    private static MovementResponse Movement(RubroResponse rubro, DateOnly occurred, decimal amount, string? merchant, string? note, Guid loggedBy) =>
        new(Guid.CreateVersion7(), rubro.Id, occurred, amount, merchant, note, MovementSource.Manual, loggedBy, Now, null);

    // ---- The month in the address (MonthScreen, #91: its rules are in MonthScreenTests) and the phone's "+"

    [Fact]
    public void An_address_with_a_month_opens_on_it()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("/movements?mes=2026-11");

        var page = Render<Routes>();

        page.WaitForAssertion(() => Assert.Equal("Noviembre de 2026", page.Find(".month").TextContent));
    }

    [Fact]
    public void The_phone_s_plus_opens_a_new_movement_from_another_screen_once_movimientos_has_loaded()
    {
        var navigation = Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("/");
        var page = Render<Routes>();

        page.WaitForAssertion(() => page.Find(".shell-fab"));
        page.Find(".shell-fab").Click();

        page.WaitForAssertion(() => Assert.Contains("Nuevo movimiento", page.Find(".mud-dialog-title").TextContent, StringComparison.Ordinal));
        Assert.EndsWith("/movements?mes=2026-12", navigation.Uri, StringComparison.Ordinal);
        Assert.Equal("Diciembre de 2026", page.Find(".month").TextContent); // the list is behind it
    }

    [Fact]
    public void Inicio_s_nuevo_movimiento_opens_movimientos_with_the_form()
    {
        var navigation = Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("/");
        var page = Render<Routes>();

        page.WaitForAssertion(() => page.Find(".new-movement"));
        page.Find(".new-movement").Click();

        page.WaitForAssertion(() => Assert.Contains("Nuevo movimiento", page.Find(".mud-dialog-title").TextContent, StringComparison.Ordinal));
        Assert.EndsWith("/movements?mes=2026-12", navigation.Uri, StringComparison.Ordinal);
    }

    [Fact]
    public void The_phone_s_plus_on_movimientos_opens_the_form_there_once()
    {
        var page = Open();

        page.Find(".shell-fab").Click();
        page.WaitForAssertion(() => page.Find(".mud-dialog"));
        DialogButton(page, "Cancelar");
        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".mud-dialog")));
        Services.GetRequiredService<NavigationManager>().NavigateTo("/movements?mes=2026-11"); // the request was taken

        page.WaitForAssertion(() => Assert.Equal("Noviembre de 2026", page.Find(".month").TextContent));
        Assert.Empty(page.FindAll(".mud-dialog"));
    }

    [Fact]
    public void The_phone_s_plus_opens_nothing_without_a_rubro_to_log_it_under()
    {
        Api.Answer(TreePath, new List<CategoryResponse>());
        var page = Open();

        page.Find(".shell-fab").Click();

        Assert.Empty(page.FindAll(".mud-dialog"));
        Assert.Contains("Para registrar movimientos", page.Find(".empty").TextContent, StringComparison.Ordinal); // says why
    }

    [Fact]
    public void A_plus_whose_movimientos_could_not_load_is_dropped_not_kept_for_later()
    {
        Api.FailOnce(MonthPath("2026-12"), HttpStatusCode.InternalServerError);
        Api.FailOnce(TreePath, HttpStatusCode.InternalServerError); // and no tree kept: nothing to log one with
        Services.GetRequiredService<NavigationManager>().NavigateTo("/");
        var page = Render<Routes>();
        page.WaitForAssertion(() => page.Find(".shell-fab"));

        page.Find(".shell-fab").Click();
        page.WaitForAssertion(() => page.FindAll("button").Single(b => b.TextContent.Trim() == "Reintentar").Click());
        page.WaitForAssertion(() => Assert.Equal("Diciembre de 2026", page.Find(".month").TextContent));
        Arrow(page, "Mes anterior");

        page.WaitForAssertion(() => Assert.Equal("Noviembre de 2026", page.Find(".month").TextContent));
        Assert.Empty(page.FindAll(".mud-dialog"));
    }

    [Fact]
    public void A_plus_while_a_change_is_being_sent_does_nothing_like_the_disabled_button()
    {
        var delete = Api.Hold($"api/movements/{Lunch.Id}", "DELETE");
        Api.Respond($"api/movements/{Lunch.Id}", HttpStatusCode.NoContent, "DELETE");
        var page = Open();
        Action(page, "Almuerzos · 13 dic · $ 23.000", "Eliminar");
        Clock.Advance(PageUndo);
        page.WaitForAssertion(() => Assert.Single(Api.To($"api/movements/{Lunch.Id}", "DELETE")));

        page.Find(".shell-fab").Click(); // while the delete is held
        delete.SetResult();
        page.WaitForAssertion(() => Assert.False(page.Find("button[aria-label='Actualizar']").HasAttribute("disabled"))); // landed
        ClickNow(page, "button[aria-label='Mes anterior']");

        page.WaitForAssertion(() => Assert.Equal("Noviembre de 2026", page.Find(".month").TextContent));
        Assert.Empty(page.FindAll(".mud-dialog"));
    }

    [Fact]
    public void A_plus_is_dropped_when_movimientos_is_left_before_it_loaded()
    {
        var load = Api.Hold(MonthPath("2026-12"));
        var navigation = Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("/");
        var page = Render<Routes>();
        page.WaitForAssertion(() => page.Find(".shell-fab"));
        page.Find(".shell-fab").Click(); // Movimientos opens and waits for its month
        page.WaitForAssertion(() => page.Find("[aria-label='Cargando']"));

        navigation.NavigateTo("/no-existe"); // left before it loaded, for a screen without a month
        load.SetResult();
        page.WaitForAssertion(() => Assert.Equal("Página no encontrada", page.Find("h1").TextContent));
        Assert.Throws<Bunit.Extensions.WaitForHelpers.WaitForFailedException>(() => // the left screen's load, once it ends, doesn't write its month here
            page.WaitForState(() => navigation.Uri.Contains("?mes=", StringComparison.Ordinal), TimeSpan.FromSeconds(1)));
        navigation.NavigateTo("/movements");

        page.WaitForAssertion(() => Assert.Equal("Diciembre de 2026", page.Find(".month").TextContent));
        Assert.Empty(page.FindAll(".mud-dialog"));
    }

    [Fact]
    public void A_movement_saved_through_the_phone_s_plus_on_movimientos_shows_in_the_list()
    {
        var tinto = Movement(Tinto, new(2026, 12, 13), 3_000m, null, null, AnaId);
        Api.Answer("api/movements", tinto, "POST", HttpStatusCode.Created);
        var page = Open();
        Api.Answer(MonthPath("2026-12"), new MovementMonthResponse(new(2026, 12, 1), 125_999.5m, [Groceries, GasBill, Lunch, Refund, tinto], []));

        page.Find(".shell-fab").Click();
        PickRubro(page, "tinto", "Tinto");
        Amount(page, "3000");
        DialogButton(page, "Agregar");

        page.WaitForAssertion(() => Assert.Equal(5, ListRows(page))); // drawn again, not only loaded
        Assert.Equal("$ 126.000", Spaces(page.Find(".total").TextContent));
    }

    [Fact]
    public void The_phone_s_plus_after_the_month_turned_catches_up_and_starts_on_today()
    {
        Api.Answer(MonthPath("2027-01"), new MovementMonthResponse(new(2027, 1, 1), 0m, [], []));
        var page = Open(); // December, left open
        Clock.SetUtcNow(new DateTimeOffset(2027, 1, 2, 9, 0, 0, TimeSpan.Zero));

        page.Find(".shell-fab").Click();

        page.WaitForAssertion(() => Assert.Equal("Sábado 02/01/2027", Day(page)));
        Assert.Equal("Enero de 2027", page.Find(".month").TextContent);
    }

    [Fact]
    public void A_plus_pressed_while_a_failed_load_is_retried_is_dropped_not_kept_for_later()
    {
        Api.FailOnce(MonthPath("2026-12"), HttpStatusCode.InternalServerError);
        Api.FailOnce(TreePath, HttpStatusCode.InternalServerError); // and no tree kept
        var page = Navigate();
        page.WaitForAssertion(() => Assert.Single(page.FindAll("button"), b => b.TextContent.Trim() == "Reintentar"));
        var retry = Api.Hold(MonthPath("2026-12"));
        page.FindAll("button").Single(b => b.TextContent.Trim() == "Reintentar").Click();

        page.Find(".shell-fab").Click(); // while it retries
        retry.SetResult();
        page.WaitForAssertion(() => Assert.Equal("Diciembre de 2026", page.Find(".month").TextContent));
        Services.GetRequiredService<NavigationManager>().NavigateTo("/movements"); // its own link, later

        page.WaitForAssertion(() => Assert.EndsWith("?mes=2026-12", Services.GetRequiredService<NavigationManager>().Uri, StringComparison.Ordinal));
        Assert.Empty(page.FindAll(".mud-dialog"));
    }

    [Fact]
    public void A_movimientos_already_left_leaves_a_new_plus_to_the_one_on_view()
    {
        var tinto = Movement(Tinto, new(2026, 12, 13), 3_000m, null, null, AnaId);
        Api.Answer("api/movements", tinto, "POST", HttpStatusCode.Created);
        var load = Api.Hold(MonthPath("2026-12"));
        var navigation = Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("/");
        var page = Render<Routes>();
        page.WaitForAssertion(() => page.Find(".shell-fab"));
        page.Find(".shell-fab").Click(); // Movimientos, still loading...
        page.WaitForAssertion(() => page.Find("[aria-label='Cargando']"));
        navigation.NavigateTo("/"); // ...left
        page.WaitForAssertion(() => page.Find(".shell-fab"));
        page.Find(".shell-fab").Click(); // and asked for again: a new Movimientos

        load.SetResult(); // both loads end: the left one's first

        page.WaitForAssertion(() => page.Find(".mud-dialog"));
        Assert.Equal(4, ListRows(page)); // drawn behind the form
        Api.Answer(MonthPath("2026-12"), new MovementMonthResponse(new(2026, 12, 1), 125_999.5m, [Groceries, GasBill, Lunch, Refund, tinto], []));
        PickRubro(page, "tinto", "Tinto");
        Amount(page, "3000");
        DialogButton(page, "Agregar");
        page.WaitForAssertion(() => Assert.Equal(5, ListRows(page))); // the screen on view reloaded
    }

    private static string MonthPath(string month) => $"api/movements?month={month}";

    private static List<string> Chips(IRenderedComponent<Routes> page) => [.. page.FindAll(".movement-chips .chip").Select(c => c.TextContent)];

    private static AngleSharp.Dom.IElement Chip(IRenderedComponent<Routes> page, string name) =>
        page.FindAll(".movement-chips .chip").Single(c => c.TextContent == name);

    private static AngleSharp.Dom.IElement DayChip(IRenderedComponent<Routes> page, string name) =>
        page.FindAll(".mud-dialog .movement-day .chip").Single(c => c.TextContent == name);

    // The list's rubros, newest day first (not the form's rubro field).
    private static List<string> ListRubros(IRenderedComponent<Routes> page) =>
        [.. page.FindAll(".movement .movement-rubro").Select(e => e.TextContent)];

    // The movements in the list (not the form's rubro field).
    private static int ListRows(IRenderedComponent<Routes> page) => page.FindAll(".movement-rubro").Count(e => e.Closest(".mud-dialog") is null);

    /// <summary>The months loaded, in order.</summary>
    private List<string> MonthsAsked() =>
        [.. Api.To("api/movements").Select(r => r.RequestUri!.PathAndQuery.TrimStart('/'))];

    private IRenderedComponent<Routes> Navigate()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("/movements");
        return Render<Routes>();
    }

    private IRenderedComponent<Routes> Open()
    {
        var page = Navigate();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll(".movement-toolbar, .empty"))); // the month loaded, not just the header
        return page;
    }

    private static void Arrow(IRenderedComponent<Routes> page, string label) => page.Find($"button[aria-label='{label}']").Click();

    /// <summary>Picks an action in a movement's menu, named as its label reads with plain spaces.</summary>
    private static void Action(IRenderedComponent<Routes> page, string movement, string action)
    {
        page.FindAll("button[aria-label]").Single(b => Spaces(b.GetAttribute("aria-label")!) == $"Acciones: {movement}").Click();
        page.WaitForAssertion(() => MenuItem(page, action).Click());
    }

    private static string? Input(IRenderedComponent<Routes> page, string css) => page.Find($".mud-dialog .{css} input").GetAttribute("value");

    private static AngleSharp.Html.Dom.IHtmlInputElement Radio(IRenderedComponent<Routes> page, string label) =>
        (AngleSharp.Html.Dom.IHtmlInputElement)page.FindAll(".mud-dialog .movement-kind .mud-radio").Single(r => r.TextContent.Trim() == label).QuerySelector("input")!;

    /// <summary>
    /// Types in the rubro field (nothing: opens it with its arrow); its matches show once typing stops for a moment, on
    /// the app's clock.
    /// </summary>
    private void Search(IRenderedComponent<Routes> page, string typed)
    {
        page.WaitForAssertion(() => page.Find(".mud-dialog .movement-rubro input"));
        if (typed.Length == 0)
        {
            page.Find(".mud-dialog .movement-rubro .mud-input-adornment button").Click(); // the arrow opens the whole list
        }
        else
        {
            page.Find(".mud-dialog .movement-rubro input").Input(typed);
        }

        Clock.Advance(TimeSpan.FromSeconds(1));
    }

    /// <summary>The matches listed, each as its name and path run together.</summary>
    private static List<string> Groups(IRenderedComponent<Routes> page) =>
        [.. page.FindAll(".mud-popover-open .movement-rubro-group").Select(g => g.TextContent)];

    /// <summary>The rubros listed, by name.</summary>
    private static List<string> RubroOptions(IRenderedComponent<Routes> page) =>
        [.. page.FindAll(".mud-popover-open .mud-list-item").Select(Name)];

    private static string Name(AngleSharp.Dom.IElement option) => option.QuerySelector(".movement-rubro-name")!.TextContent;

    private void PickRubro(IRenderedComponent<Routes> page, string typed, string rubro)
    {
        Search(page, typed);
        page.WaitForAssertion(() => page.FindAll(".mud-popover-open .mud-list-item").First(i => Name(i) == rubro).Click());
        page.WaitForAssertion(() => Assert.Equal(rubro, Input(page, "movement-rubro")));
    }

    private static void Amount(IRenderedComponent<Routes> page, string typed)
    {
        page.WaitForAssertion(() => page.Find(".mud-dialog .movement-amount input"));
        page.Find(".mud-dialog .movement-amount input").Input(typed);
    }

    /// <summary>The day the form will save, as it reads beside the date chips ("Domingo 13/12/2026").</summary>
    private static string Day(IRenderedComponent<Routes> page) => page.Find(".mud-dialog .day-choice-shown").TextContent;

    /// <summary>Opens «Otra fecha» (if not open yet) and types a date.</summary>
    private static void Date(IRenderedComponent<Routes> page, string typed)
    {
        if (page.FindAll(".mud-dialog .movement-date input").Count == 0)
        {
            page.FindAll(".mud-dialog .movement-day .chip").Single(c => c.TextContent == "Otra fecha").Click();
        }

        page.WaitForAssertion(() => page.Find(".mud-dialog .movement-date input"));
        page.Find(".mud-dialog .movement-date input").Input(typed); // read as it is typed (#162)
    }
}
