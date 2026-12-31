using System.Net;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Teddy.Contracts.Auth;
using Teddy.Contracts.Categories;
using Teddy.Domain.Categories;
using Teddy.Domain.Members;
using Teddy.Ui.Shell;

namespace Teddy.Ui.Tests.Categories;

/// <summary>The category tree screen (#21). Names and amounts are made up.</summary>
public class CategoriesPageTests : UiTestContext
{
    private static readonly MeResponse AdminMe = Member with { Role = MemberRole.Admin, DisplayName = "Admin" };
    private static readonly Guid FoodId = Guid.CreateVersion7();
    private static readonly Guid HomeId = Guid.CreateVersion7();
    private static readonly Guid MarketId = Guid.CreateVersion7();
    private static readonly Guid OutsideId = Guid.CreateVersion7();
    private static readonly Guid FruitId = Guid.CreateVersion7();
    private static readonly Guid MeatId = Guid.CreateVersion7();
    private static readonly Guid CleaningId = Guid.CreateVersion7();

    private static readonly List<CategoryResponse> Tree =
    [
        new(FoodId, "Comida", 150_000m, null,
        [
            new(MarketId, FoodId, "Mercado", null, [new(FruitId, MarketId, "Frutas", null), new(MeatId, MarketId, "Carnes", null)]),
            new(OutsideId, FoodId, "Restaurantes", null, []),
        ], "#5BD46A", CategoryKind.Spending),
        new(HomeId, "Hogar", -20_000.5m, null, [new(CleaningId, HomeId, "Aseo", null, [])], "#8FA3B8", CategoryKind.Spending),
    ];

    public CategoriesPageTests()
    {
        Api.Answer("api/me", AdminMe);
        Api.Answer("api/categories", Tree);
    }

    // ---- Reading

    [Fact]
    public void Everyone_sees_the_tree_in_order_with_each_categorys_opening_balance()
    {
        var page = Open();
        Expand(page, "Comida");

        Assert.Equal(["Comida", "Hogar"], page.FindAll(".tree-category h2").Select(h => h.TextContent));
        Assert.Equal(["$ 150.000", "-$ 20.001"], page.FindAll(".tree-category .balance").Select(b => Spaces(b.TextContent)));
        Assert.Equal(["Mercado", "Restaurantes"], page.FindAll(".tree-category")[0].QuerySelectorAll(".tree-concept h3").Select(h => h.TextContent));
        Assert.Equal(["Frutas", "Carnes"], page.FindAll(".tree-category")[0].QuerySelectorAll(".tree-rubro").Select(r => r.TextContent.Trim()));
    }

    [Fact]
    public void A_member_reads_the_tree_without_ways_to_change_it()
    {
        Api.Answer("api/me", Member);
        var page = Open();
        Expand(page, "Comida");

        Assert.Empty(page.FindAll(".tree-item-menu"));
        Assert.Empty(page.FindAll(".tree-add-concept, .tree-add-rubro, .tree-show-archived"));
        Assert.Empty(page.FindAll(".tree-add-category"));
        Assert.Contains(Menu(page), l => l == "Categorías"); // in everyone's menu
    }

    [Theory]
    [InlineData(false, "Todavía no hay categorías. Quien administra el presupuesto las agrega.")]
    [InlineData(true, "No hay categorías activas. Agrega una con «Nueva categoría», o activa «Mostrar archivadas» para restaurar alguna.")]
    public void An_empty_tree_says_who_adds_the_first_category(bool admin, string text)
    {
        Api.Answer("api/me", admin ? AdminMe : Member);
        Api.Answer("api/categories", new List<CategoryResponse>());

        var page = Navigate();

        page.WaitForAssertion(() => Assert.Equal(text, page.Find(".empty").TextContent.Trim()));
    }

    [Fact]
    public void A_tree_that_cannot_be_loaded_offers_to_retry()
    {
        Api.Respond("api/categories", HttpStatusCode.InternalServerError);
        var page = Navigate();
        page.WaitForAssertion(() => Assert.Contains("No se pudieron cargar las categorías.", page.Markup, StringComparison.Ordinal));

        Api.Answer("api/categories", Tree);
        page.FindAll("button").Single(b => b.TextContent.Trim() == "Reintentar").Click();

        page.WaitForAssertion(() => Assert.Equal(2, page.FindAll(".tree-category").Count));
    }

    // ---- Keeping it fresh (D29)

    [Fact]
    public void The_tree_reloads_when_the_app_comes_back_to_the_front_and_with_the_refresh_button()
    {
        var page = Open();
        Assert.Single(Api.To("api/categories"));

        page.InvokeAsync(() => Services.GetRequiredService<AppFocus>().OnReturned());
        page.WaitForAssertion(() => Assert.Equal(2, Api.To("api/categories").Count()));
        page.Find("button[aria-label='Actualizar']").Click();

        page.WaitForAssertion(() => Assert.Equal(3, Api.To("api/categories").Count()));
    }

    [Fact]
    public void A_reload_that_fails_keeps_what_was_shown_and_says_so()
    {
        var page = Open();
        Api.Respond("api/categories", HttpStatusCode.InternalServerError);

        page.Find("button[aria-label='Actualizar']").Click();

        page.WaitForAssertion(() => Assert.Contains("No se pudo actualizar la lista", page.Markup, StringComparison.Ordinal));
        Assert.Equal(2, page.FindAll(".tree-category").Count);
    }

    [Fact]
    public void Leaving_the_page_stops_reloading_when_the_app_returns()
    {
        var page = Open();
        Services.GetRequiredService<NavigationManager>().NavigateTo("/devices");
        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".tree-category")));

        page.InvokeAsync(() => Services.GetRequiredService<AppFocus>().OnReturned());

        Assert.Single(Api.To("api/categories"));
    }

    // ---- Adding and editing

    [Fact]
    public void An_admin_adds_a_category_with_its_opening_balance()
    {
        Api.Answer("api/categories", new CategoryResponse(Guid.CreateVersion7(), "Viajes", 50_000m, null, [], "#A6EBAE", CategoryKind.Spending), "POST", HttpStatusCode.Created);
        var page = Open();

        page.Find(".tree-add-category").Click();
        Fill(page, "Viajes", balance: "50000");
        DialogButton(page, "Agregar");

        page.WaitForAssertion(() => Assert.Single(Api.To("api/categories", "POST")));
        Assert.Equal(new CategoryRequest("Viajes", 50_000m, "#A6EBAE", CategoryKind.Spending), Api.Body<CategoryRequest>(Api.To("api/categories", "POST").Single())); // the first colour free
        page.WaitForAssertion(() => Assert.Equal(2, Api.To("api/categories").Count())); // reloaded
    }

    [Fact]
    public void An_empty_name_is_pointed_out_once_agregar_is_tried_and_cancelling_sends_nothing()
    {
        var page = Open();
        page.Find(".tree-add-category").Click();
        page.WaitForAssertion(() => page.Find(".mud-dialog"));
        Assert.DoesNotContain("Escribe un nombre.", page.Find(".mud-dialog").TextContent, StringComparison.Ordinal); // not as it opens
        Assert.Equal("Ej. Mascotas", page.Find(".mud-dialog .tree-item-name input").GetAttribute("placeholder"));

        DialogButton(page, "Agregar"); // clickable: it says what's missing

        page.WaitForAssertion(() => Assert.Contains("Escribe un nombre.", page.Find(".mud-dialog .tree-item-name").TextContent, StringComparison.Ordinal));
        Assert.Empty(Api.To("api/categories", "POST"));
        Fill(page, "Viajes");
        page.WaitForAssertion(() => Assert.DoesNotContain("Escribe un nombre.", page.Find(".mud-dialog .tree-item-name").TextContent, StringComparison.Ordinal));
        DialogButton(page, "Cancelar");
        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".mud-dialog")));
        Assert.Empty(Api.To("api/categories", "POST"));
    }

    [Fact]
    public void An_admin_adds_concepts_and_rubros_where_they_belong()
    {
        Api.Answer($"api/categories/{FoodId}/concepts", new ConceptResponse(Guid.CreateVersion7(), FoodId, "Domicilios", null, []), "POST", HttpStatusCode.Created);
        Api.Answer($"api/concepts/{MarketId}/rubros", new RubroResponse(Guid.CreateVersion7(), MarketId, "Lácteos", null), "POST", HttpStatusCode.Created);
        var page = Open();
        Expand(page, "Comida");

        page.FindAll(".tree-category")[0].QuerySelector(".tree-add-concept")!.Click();
        Fill(page, "Domicilios");
        DialogButton(page, "Agregar");
        page.WaitForAssertion(() => Assert.Single(Api.To($"api/categories/{FoodId}/concepts", "POST")));
        page.FindAll(".tree-category")[0].QuerySelector(".tree-add-rubro")!.Click();
        Fill(page, "Lácteos");
        DialogButton(page, "Agregar");

        page.WaitForAssertion(() => Assert.Single(Api.To($"api/concepts/{MarketId}/rubros", "POST")));
        Assert.Equal(new AddTreeItemRequest("Domicilios"), Api.Body<AddTreeItemRequest>(Api.To($"api/categories/{FoodId}/concepts", "POST").Single()));
        Assert.Equal(new AddTreeItemRequest("Lácteos"), Api.Body<AddTreeItemRequest>(Api.To($"api/concepts/{MarketId}/rubros", "POST").Single()));
    }

    [Fact]
    public void Editing_a_category_shows_its_name_and_balance_and_saves_both()
    {
        Api.Respond($"api/categories/{FoodId}", HttpStatusCode.NoContent, "PUT");
        var page = Open();

        Action(page, "Comida", "Editar");
        page.WaitForAssertion(() => Assert.Equal("Comida", page.Find(".mud-dialog .tree-item-name input").GetAttribute("value")));
        Fill(page, "Alimentación", balance: "160000");
        DialogButton(page, "Guardar");

        page.WaitForAssertion(() => Assert.Single(Api.To($"api/categories/{FoodId}", "PUT")));
        Assert.Equal(new CategoryRequest("Alimentación", 160_000m, null, null), Api.Body<CategoryRequest>(Api.To($"api/categories/{FoodId}", "PUT").Single())); // colour and savings untouched: kept
    }

    // ---- Colour and savings (#91)

    [Fact]
    public void Each_category_shows_its_colour()
    {
        var page = Open();

        Assert.Equal(["--swatch: light-dark(#1E772C, #5BD46A)", "--swatch: light-dark(#546C85, #8FA3B8)"], page.FindAll(".category-dot").Select(d => d.GetAttribute("style")));
        Assert.All(page.FindAll(".category-dot"), d => Assert.Equal("true", d.GetAttribute("aria-hidden"))); // the name says which
    }

    [Fact]
    public void A_colour_outside_the_palette_shows_the_plain_dot_and_no_swatch_and_a_rename_still_saves()
    {
        Api.Answer("api/categories", new List<CategoryResponse> { Tree[0] with { Color = "#000000; position: fixed" }, Tree[1] });
        Api.Respond($"api/categories/{FoodId}", HttpStatusCode.NoContent, "PUT");
        var page = Open();

        Assert.Equal([null, "--swatch: light-dark(#546C85, #8FA3B8)"], page.FindAll(".category-dot").Select(d => d.GetAttribute("style")));
        Action(page, "Comida", "Editar");
        page.WaitForAssertion(() => page.Find(".mud-dialog .tree-item-color"));
        Assert.DoesNotContain(page.FindAll(".mud-dialog .swatch input"), i => Input(i).IsChecked);
        Fill(page, "Alimentación");
        DialogButton(page, "Guardar");

        page.WaitForAssertion(() => Assert.Single(Api.To($"api/categories/{FoodId}", "PUT")));
        Assert.Equal(new CategoryRequest("Alimentación", 150_000m, null, null), Api.Body<CategoryRequest>(Api.To($"api/categories/{FoodId}", "PUT").Single()));
    }

    [Fact]
    public void A_new_category_waits_for_the_tree_its_colour_is_picked_from()
    {
        var release = Api.Hold("api/categories");
        var page = Navigate();

        page.WaitForAssertion(() => Assert.True(AddCategoryButton(page).HasAttribute("disabled")));
        release.SetResult();

        page.WaitForAssertion(() => Assert.False(AddCategoryButton(page).HasAttribute("disabled")));
    }

    private static AngleSharp.Dom.IElement AddCategoryButton(IRenderedComponent<Routes> page) =>
        page.Find(".tree-add-category");

    [Fact]
    public void Archived_categories_don_t_hold_a_colour_for_a_new_one()
    {
        var travel = new CategoryResponse(Guid.CreateVersion7(), "Viajes", 0m, Now, [], "#A6EBAE", CategoryKind.Spending);
        var page = Open();
        Api.Answer("api/categories", new List<CategoryResponse>(Tree) { travel });
        page.Find(".tree-show-archived input").Change(true);
        page.WaitForAssertion(() => Assert.Equal(3, page.FindAll(".tree-category").Count));

        page.Find(".tree-add-category").Click();

        page.WaitForAssertion(() => Assert.Equal("Verde claro", Checked(page).GetAttribute("aria-label"))); // #A6EBAE, though the archived one has it
    }

    [Fact]
    public void A_new_category_starts_on_the_first_free_colour_and_del_mes_and_an_admin_picks_another_and_makes_it_a_savings_one()
    {
        Api.Answer("api/categories", new CategoryResponse(Guid.CreateVersion7(), "Ahorros", 0m, null, [], "#B69CFF", CategoryKind.Savings), "POST", HttpStatusCode.Created);
        var page = Open();
        page.Find(".tree-add-category").Click();
        page.WaitForAssertion(() => page.Find(".mud-dialog .tree-item-color"));

        Assert.Equal(12, page.FindAll(".mud-dialog .swatch input[type=radio]").Count); // the 14, but the two the other categories have
        Assert.DoesNotContain(page.FindAll(".mud-dialog .swatch input"), i => i.GetAttribute("aria-label") is "Verde" or "Gris azulado");
        Assert.Equal("Verde claro", Checked(page).GetAttribute("aria-label")); // #A6EBAE: the first not used
        Assert.Equal("Del mes", CheckedKind(page));
        Assert.Equal(["Del mes", "Fondo", "Ahorro"], page.FindAll(".mud-dialog .tree-item-kind .kind-label").Select(r => r.TextContent));
        Assert.All(page.FindAll(".mud-dialog .tree-item-kind .mud-radio"), r => Assert.NotNull(r.QuerySelector(".kind-hint"))); // read with the radio
        Fill(page, "Ahorros");
        page.FindAll(".mud-dialog .swatch input").Single(i => i.GetAttribute("aria-label") == "Lila").Change(true);
        PickKind(page, "Ahorro");
        DialogButton(page, "Agregar");

        page.WaitForAssertion(() => Assert.Single(Api.To("api/categories", "POST")));
        Assert.Equal(new CategoryRequest("Ahorros", 0m, "#B69CFF", CategoryKind.Savings), Api.Body<CategoryRequest>(Api.To("api/categories", "POST").Single()));
    }

    [Fact]
    public void Editing_a_category_starts_from_its_colour_and_kind_and_sends_only_what_changed()
    {
        Api.Answer("api/categories", new List<CategoryResponse> { Tree[0] with { Color = "#FF7FA8", Kind = CategoryKind.Savings }, Tree[1] });
        Api.Respond($"api/categories/{FoodId}", HttpStatusCode.NoContent, "PUT");
        var page = Open();

        Action(page, "Comida", "Editar");
        page.WaitForAssertion(() => Assert.Equal("Fucsia", Checked(page).GetAttribute("aria-label")));
        Assert.Equal("Ahorro", CheckedKind(page));
        PickKind(page, "Fondo");
        DialogButton(page, "Guardar");

        page.WaitForAssertion(() => Assert.Single(Api.To($"api/categories/{FoodId}", "PUT")));
        Assert.Equal(new CategoryRequest("Comida", 150_000m, null, CategoryKind.Fund), Api.Body<CategoryRequest>(Api.To($"api/categories/{FoodId}", "PUT").Single())); // only what changed
    }

    [Fact]
    public void Editing_a_category_s_colour_sends_the_new_one_and_keeps_its_kind()
    {
        Api.Respond($"api/categories/{FoodId}", HttpStatusCode.NoContent, "PUT");
        var page = Open();

        Action(page, "Comida", "Editar");
        page.WaitForAssertion(() => Assert.Equal("Verde", Checked(page).GetAttribute("aria-label")));
        page.FindAll(".mud-dialog .swatch input").Single(i => i.GetAttribute("aria-label") == "Lila").Change(true);
        DialogButton(page, "Guardar");

        page.WaitForAssertion(() => Assert.Single(Api.To($"api/categories/{FoodId}", "PUT")));
        Assert.Equal(new CategoryRequest("Comida", 150_000m, "#B69CFF", null), Api.Body<CategoryRequest>(Api.To($"api/categories/{FoodId}", "PUT").Single()));
    }

    [Fact]
    public void Concepts_and_rubros_have_no_colour_nor_kind()
    {
        var page = Open();
        Expand(page, "Comida");

        page.FindAll(".tree-category")[0].QuerySelector(".tree-add-concept")!.Click();
        page.WaitForAssertion(() => page.Find(".mud-dialog .tree-item-name"));

        Assert.Empty(page.FindAll(".mud-dialog .tree-item-color"));
        Assert.Empty(page.FindAll(".mud-dialog .tree-item-kind"));
    }

    private static string CheckedKind(IRenderedComponent<Routes> page) =>
        page.FindAll(".mud-dialog .tree-item-kind .mud-radio").Single(r => Input(r.QuerySelector("input")!).IsChecked).QuerySelector(".kind-label")!.TextContent;

    private static void PickKind(IRenderedComponent<Routes> page, string kind) =>
        page.FindAll(".mud-dialog .tree-item-kind .mud-radio").Single(r => r.QuerySelector(".kind-label")!.TextContent == kind).QuerySelector("input")!.Click();

    private static AngleSharp.Dom.IElement Checked(IRenderedComponent<Routes> page) =>
        page.FindAll(".mud-dialog .swatch input").Single(i => Input(i).IsChecked);

    private static AngleSharp.Html.Dom.IHtmlInputElement Input(AngleSharp.Dom.IElement element) => (AngleSharp.Html.Dom.IHtmlInputElement)element;

    [Fact]
    public void Editing_a_concept_can_move_it_to_another_category()
    {
        Api.Respond($"api/concepts/{OutsideId}", HttpStatusCode.NoContent, "PUT");
        var page = Open();
        Expand(page, "Comida");

        Action(page, "Restaurantes", "Editar");
        Choose(page, "Hogar");
        DialogButton(page, "Guardar");

        page.WaitForAssertion(() => Assert.Single(Api.To($"api/concepts/{OutsideId}", "PUT")));
        Assert.Equal(new EditConceptRequest("Restaurantes", HomeId), Api.Body<EditConceptRequest>(Api.To($"api/concepts/{OutsideId}", "PUT").Single()));
    }

    [Fact]
    public void Editing_a_rubro_offers_every_active_concept_by_category()
    {
        Api.Respond($"api/rubros/{FruitId}", HttpStatusCode.NoContent, "PUT");
        var page = Open();
        Expand(page, "Comida");

        Action(page, "Frutas", "Editar");
        Choose(page, "Hogar › Aseo");
        Fill(page, "Frutas y verduras");
        DialogButton(page, "Guardar");

        page.WaitForAssertion(() => Assert.Single(Api.To($"api/rubros/{FruitId}", "PUT")));
        Assert.Equal(new EditRubroRequest("Frutas y verduras", CleaningId, FedAccountId: null), Api.Body<EditRubroRequest>(Api.To($"api/rubros/{FruitId}", "PUT").Single()));
    }

    // ---- Order, archive, restore

    [Theory]
    [InlineData("Hogar", "Subir", "api/categories/order", "Hogar,Comida")]
    [InlineData("Comida", "Bajar", "api/categories/order", "Hogar,Comida")]
    [InlineData("Restaurantes", "Subir", "categories/{food}/concepts/order", "Restaurantes,Mercado")]
    [InlineData("Mercado", "Bajar", "categories/{food}/concepts/order", "Restaurantes,Mercado")]
    [InlineData("Carnes", "Subir", "concepts/{market}/rubros/order", "Carnes,Frutas")]
    [InlineData("Frutas", "Bajar", "concepts/{market}/rubros/order", "Carnes,Frutas")]
    public void Subir_and_bajar_send_the_whole_new_order(string item, string action, string path, string order)
    {
        var orderPath = path.StartsWith("api/", StringComparison.Ordinal)
            ? path
            : "api/" + path.Replace("{food}", FoodId.ToString(), StringComparison.Ordinal).Replace("{market}", MarketId.ToString(), StringComparison.Ordinal);
        Api.Respond(orderPath, HttpStatusCode.NoContent, "PUT");
        var page = Open();
        Expand(page, "Comida");

        Action(page, item, action);

        page.WaitForAssertion(() => Assert.Single(Api.To(orderPath, "PUT")));
        Assert.Equal(order.Split(',').Select(IdOf), Api.Body<TreeOrderRequest>(Api.To(orderPath, "PUT").Single()).Ids);
    }

    [Fact]
    public void The_first_item_cant_go_up_nor_the_last_down()
    {
        var page = Open();

        OpenMenu(page, MenuLabel("Comida"));
        page.WaitForAssertion(() => Assert.True(MenuItem(page, "Subir").ClassList.Contains("mud-disabled") || MenuItem(page, "Subir").HasAttribute("disabled")));
        Assert.False(MenuItem(page, "Bajar").ClassList.Contains("mud-disabled") || MenuItem(page, "Bajar").HasAttribute("disabled"));
    }

    [Theory]
    [InlineData("Comida", "categories", "Se archivará con sus conceptos y rubros.")]
    [InlineData("Mercado", "concepts", "Se archivará con sus rubros.")]
    [InlineData("Frutas", "rubros", "Ya no se podrá elegir para nuevos movimientos.")]
    public void Archiving_asks_first_and_says_what_goes_with_it(string name, string kind, string explanation)
    {
        var id = name switch { "Comida" => FoodId, "Mercado" => MarketId, _ => FruitId };
        Api.Respond($"api/{kind}/{id}/archive", HttpStatusCode.NoContent, "POST");
        var page = Open();
        Expand(page, "Comida");

        Action(page, name, "Archivar");
        page.WaitForAssertion(() => Assert.Contains(explanation, page.Find(".mud-dialog").TextContent, StringComparison.Ordinal));
        DialogButton(page, "Archivar");

        page.WaitForAssertion(() => Assert.Single(Api.To($"api/{kind}/{id}/archive", "POST")));
    }

    [Fact]
    public void Cancelling_an_archive_sends_nothing()
    {
        var page = Open();

        Action(page, "Comida", "Archivar");
        DialogButton(page, "Cancelar");

        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".mud-dialog")));
        Assert.Empty(Api.To($"api/categories/{FoodId}/archive", "POST"));
    }

    [Fact]
    public void Archived_items_show_on_request_and_can_be_restored()
    {
        var travel = new CategoryResponse(Guid.CreateVersion7(), "Viajes", 0m, Now, [new(Guid.CreateVersion7(), Guid.Empty, "Hoteles", Now, [])], "#A6EBAE", CategoryKind.Spending);
        var withArchived = new List<CategoryResponse>(Tree) { travel };
        var page = Open();
        Api.Answer("api/categories", withArchived);
        Api.Respond($"api/categories/{travel.Id}/restore", HttpStatusCode.NoContent, "POST");

        page.Find(".tree-show-archived input").Change(true);
        page.WaitForAssertion(() => Assert.Equal(3, page.FindAll(".tree-category").Count));
        Assert.Equal("?includeArchived=true", Api.To("api/categories").Last().RequestUri!.Query);
        Assert.Contains("Archivado", page.FindAll(".tree-category")[2].TextContent, StringComparison.Ordinal);
        Expand(page, "Viajes");
        Assert.Empty(page.FindAll(".tree-category")[2].QuerySelectorAll(".tree-concept .tree-item-menu, .tree-add-concept")); // nothing to change inside until restored
        Action(page, "Viajes", "Restaurar");

        page.WaitForAssertion(() => Assert.Single(Api.To($"api/categories/{travel.Id}/restore", "POST")));
    }

    // ---- When a change is refused

    [Theory]
    [InlineData(HttpStatusCode.Conflict, "name", ".tree-item-name", "Ya hay uno activo con ese nombre en el mismo lugar.", true)]
    [InlineData(HttpStatusCode.BadRequest, "name", ".tree-item-name", "El nombre debe tener entre 1 y 100 caracteres, sin caracteres invisibles.", false)]
    [InlineData(HttpStatusCode.BadRequest, "openingBalance", ".tree-item-balance", "Hasta 2 decimales y 12 cifras.", false)]
    [InlineData(HttpStatusCode.InternalServerError, null, ".general-error", "No se pudo guardar. Inténtalo de nuevo.", false)]
    public void A_refusal_about_what_was_typed_keeps_the_dialog_open_with_the_text(
        HttpStatusCode status, string? field, string where, string message, bool reloads)
    {
        Api.Raw($"api/categories/{FoodId}", status, FakeApi.Problem(field), "PUT");
        var page = Open();

        Action(page, "Comida", "Editar");
        Fill(page, "Hogar nuevo");
        DialogButton(page, "Guardar");

        page.WaitForAssertion(() => Assert.Contains(message, page.Find($".mud-dialog {where}").TextContent, StringComparison.Ordinal));
        Assert.Equal("Hogar nuevo", page.Find(".mud-dialog .tree-item-name input").GetAttribute("value")); // what was typed is kept
        page.WaitForAssertion(() => Assert.Equal(reloads ? 2 : 1, Api.To("api/categories").Count())); // a clash: the list behind may be old
    }

    [Fact]
    public void A_refusal_at_a_field_goes_once_that_field_changes()
    {
        Api.Raw($"api/categories/{FoodId}", HttpStatusCode.Conflict, FakeApi.Problem("name"), "PUT");
        Api.Raw($"api/categories/{FoodId}", HttpStatusCode.BadRequest, FakeApi.Problem("openingBalance"), "PUT");
        var page = Open();
        Action(page, "Comida", "Editar");
        Fill(page, "Hogar", balance: "100");
        DialogButton(page, "Guardar");
        page.WaitForAssertion(() => Assert.Contains("Hasta 2 decimales y 12 cifras.", page.Find(".mud-dialog .tree-item-balance").TextContent, StringComparison.Ordinal));

        page.Find(".mud-dialog .tree-item-balance input").Input("200");

        page.WaitForAssertion(() => Assert.DoesNotContain("Hasta 2 decimales", page.Find(".mud-dialog .tree-item-balance").TextContent, StringComparison.Ordinal));
        Api.Raw($"api/categories/{FoodId}", HttpStatusCode.Conflict, FakeApi.Problem("name"), "PUT");
        DialogButton(page, "Guardar");
        page.WaitForAssertion(() => Assert.Contains("Ya hay uno activo", page.Find(".mud-dialog .tree-item-name").TextContent, StringComparison.Ordinal));
        page.Find(".mud-dialog .tree-item-name input").Input("Hogar 2");
        page.WaitForAssertion(() => Assert.DoesNotContain("Ya hay uno activo", page.Find(".mud-dialog .tree-item-name").TextContent, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(HttpStatusCode.Conflict, null, "La lista cambió mientras tanto y se actualizó. Revísala y vuelve a intentarlo.", true)]
    [InlineData(HttpStatusCode.NotFound, null, "Ya no existe: la lista se actualizó.", true)]
    [InlineData(HttpStatusCode.Forbidden, null, "Ya no puedes cambiar las categorías: tu rol cambió.", false)]
    public void A_refusal_because_the_tree_or_the_role_changed_closes_the_dialog_and_says_why(
        HttpStatusCode status, string? field, string message, bool reloads)
    {
        Api.Raw($"api/categories/{FoodId}", status, FakeApi.Problem(field), "PUT");
        var page = Open();

        Action(page, "Comida", "Editar");
        Fill(page, "Comida");
        DialogButton(page, "Guardar");

        page.WaitForAssertion(() => Assert.Contains(message, page.Markup, StringComparison.Ordinal));
        Assert.Empty(page.FindAll(".mud-dialog"));
        Assert.Equal(reloads ? 2 : 1, Api.To("api/categories").Count());
    }

    [Fact]
    public void A_place_that_is_gone_when_moving_says_so_and_reloads()
    {
        Api.Raw($"api/concepts/{OutsideId}", HttpStatusCode.Conflict, FakeApi.Problem("categoryId"), "PUT");
        var page = Open();
        Expand(page, "Comida");

        Action(page, "Restaurantes", "Editar");
        Choose(page, "Hogar");
        DialogButton(page, "Guardar");

        page.WaitForAssertion(() => Assert.Contains("El lugar elegido ya no está disponible: la lista se actualizó.", page.Markup, StringComparison.Ordinal));
        Assert.Equal(2, Api.To("api/categories").Count());
    }

    [Fact]
    public void A_refused_menu_action_says_why()
    {
        Api.Raw("api/categories/order", HttpStatusCode.Forbidden, "{}", "PUT");
        var page = Open();

        Action(page, "Hogar", "Subir");

        page.WaitForAssertion(() => Assert.Contains("Ya no puedes cambiar las categorías: tu rol cambió.", page.Markup, StringComparison.Ordinal));
    }

    [Fact]
    public void Buttons_and_menus_wait_while_a_change_is_sent()
    {
        var release = Api.Hold("api/categories/order", "PUT");
        Api.Respond("api/categories/order", HttpStatusCode.NoContent, "PUT");
        var page = Open();

        Action(page, "Hogar", "Subir");

        page.WaitForAssertion(() => Assert.True(page.Find("button[aria-label='Actualizar']").HasAttribute("disabled")));
        Assert.True(page.Find(".tree-add-category").HasAttribute("disabled"));
        release.SetResult();
        page.WaitForAssertion(() => Assert.False(page.Find("button[aria-label='Actualizar']").HasAttribute("disabled")));
    }

    [Theory]
    [InlineData("concepts")]
    [InlineData("rubros")]
    public void An_archived_concept_or_rubro_is_restored_from_its_menu(string kind)
    {
        var oldConcept = new ConceptResponse(Guid.CreateVersion7(), FoodId, "Antojos", Now, []);
        var oldRubro = new RubroResponse(Guid.CreateVersion7(), MarketId, "Dulces", Now);
        var food = Tree[0] with { Concepts = [Tree[0].Concepts[0] with { Rubros = [.. Tree[0].Concepts[0].Rubros, oldRubro] }, Tree[0].Concepts[1], oldConcept] };
        Api.Answer("api/categories", new List<CategoryResponse> { food, Tree[1] });
        var (name, id) = kind == "concepts" ? ("Antojos", oldConcept.Id) : ("Dulces", oldRubro.Id);
        Api.Respond($"api/{kind}/{id}/restore", HttpStatusCode.NoContent, "POST");
        var page = Open();
        Expand(page, "Comida");

        Action(page, name, "Restaurar");

        page.WaitForAssertion(() => Assert.Single(Api.To($"api/{kind}/{id}/restore", "POST")));
    }

    [Fact]
    public void A_refused_restore_says_what_to_do()
    {
        var travel = new CategoryResponse(Guid.CreateVersion7(), "Viajes", 0m, Now, [], "#A6EBAE", CategoryKind.Spending);
        Api.Answer("api/categories", new List<CategoryResponse>(Tree) { travel });
        Api.Raw($"api/categories/{travel.Id}/restore", HttpStatusCode.Conflict, "{}", "POST");
        var page = Open();

        Action(page, "Viajes", "Restaurar");

        page.WaitForAssertion(() => Assert.Contains("Ya hay una categoría activa con ese nombre: cambia uno de los dos.", page.Markup, StringComparison.Ordinal));
    }

    [Fact]
    public void A_refused_concept_or_rubro_restore_says_what_to_do()
    {
        var oldRubro = new RubroResponse(Guid.CreateVersion7(), MarketId, "Dulces", Now);
        var food = Tree[0] with { Concepts = [Tree[0].Concepts[0] with { Rubros = [.. Tree[0].Concepts[0].Rubros, oldRubro] }, Tree[0].Concepts[1]] };
        Api.Answer("api/categories", new List<CategoryResponse> { food, Tree[1] });
        Api.Raw($"api/rubros/{oldRubro.Id}/restore", HttpStatusCode.Conflict, "{}", "POST");
        var page = Open();
        Expand(page, "Comida");

        Action(page, "Dulces", "Restaurar");

        page.WaitForAssertion(() => Assert.Contains("No se pudo restaurar: su lugar está archivado", page.Markup, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Restaurantes", "concepts", OutsideIdName)]
    [InlineData("Frutas", "rubros", MarketIdName)]
    public void Renaming_without_moving_keeps_the_current_place(string item, string kind, string parent)
    {
        var id = IdOf(item);
        Api.Respond($"api/{kind}/{id}", HttpStatusCode.NoContent, "PUT");
        var page = Open();
        Expand(page, "Comida");

        Action(page, item, "Editar");
        Fill(page, $"{item} 2");
        DialogButton(page, "Guardar");

        page.WaitForAssertion(() => Assert.Single(Api.To($"api/{kind}/{id}", "PUT")));
        var body = Api.Bodies[Api.To($"api/{kind}/{id}", "PUT").Single()]!;
        Assert.Contains(IdOf(parent).ToString(), body, StringComparison.Ordinal);
    }

    [Fact]
    public void An_archived_sibling_is_left_out_of_a_new_order()
    {
        var oldRubro = new RubroResponse(Guid.CreateVersion7(), MarketId, "Dulces", Now);
        var market = Tree[0].Concepts[0] with { Rubros = [Tree[0].Concepts[0].Rubros[0], oldRubro, Tree[0].Concepts[0].Rubros[1]] };
        Api.Answer("api/categories", new List<CategoryResponse> { Tree[0] with { Concepts = [market, Tree[0].Concepts[1]] }, Tree[1] });
        Api.Respond($"api/concepts/{MarketId}/rubros/order", HttpStatusCode.NoContent, "PUT");
        var page = Open();
        Expand(page, "Comida");

        OpenMenu(page, MenuLabel("Carnes")); // last among the active ones, although the archived one sits between
        page.WaitForAssertion(() => Assert.True(MenuItem(page, "Bajar").ClassList.Contains("mud-disabled") || MenuItem(page, "Bajar").HasAttribute("disabled")));
        MenuItem(page, "Subir").Click();

        page.WaitForAssertion(() => Assert.Single(Api.To($"api/concepts/{MarketId}/rubros/order", "PUT")));
        Assert.Equal([MeatId, FruitId], Api.Body<TreeOrderRequest>(Api.To($"api/concepts/{MarketId}/rubros/order", "PUT").Single()).Ids);
    }

    [Theory]
    [InlineData("1.250,50", "1250.50", "$ 1.250,50")]
    [InlineData("-20.000,5", "-20000.5", "-$ 20.000,50")]
    [InlineData("150000", "150000", "$ 150.000")]
    [InlineData("1250.5", "12505", "$ 12.505")] // a dot is a thousands separator here: the preview shows it before saving
    public void A_balance_is_read_the_Colombian_way_and_shown_as_it_will_be_saved(string typed, string saved, string shown)
    {
        Api.Answer("api/categories", new CategoryResponse(Guid.CreateVersion7(), "Viajes", 0m, null, [], "#A6EBAE", CategoryKind.Spending), "POST", HttpStatusCode.Created);
        var page = Open();

        page.Find(".tree-add-category").Click();
        Fill(page, "Viajes", balance: typed);

        page.WaitForAssertion(() => Assert.Contains($"Se guardará: {shown}", Spaces(page.Find(".mud-dialog .tree-item-balance").TextContent), StringComparison.Ordinal));
        DialogButton(page, "Agregar");
        page.WaitForAssertion(() => Assert.Single(Api.To("api/categories", "POST")));
        Assert.Equal(decimal.Parse(saved, System.Globalization.CultureInfo.InvariantCulture), Api.Body<CategoryRequest>(Api.To("api/categories", "POST").Single()).OpeningBalance);
    }

    [Fact]
    public void A_balance_keeps_two_decimals_at_most_as_it_is_typed()
    {
        var page = Open();
        page.Find(".tree-add-category").Click();

        Fill(page, "Viajes", balance: "0,001");

        page.WaitForAssertion(() => Assert.Equal("0,00", page.Find(".mud-dialog .tree-item-balance input").GetAttribute("value"))); // the third never shows
        Assert.False(DialogButtonElement(page, "Agregar").HasAttribute("disabled"));
    }

    [Theory]
    [InlineData("abc", "")]         // letters are dropped
    [InlineData("-", "-")]          // a minus alone: not an amount yet
    [InlineData("1,250.50", "1,25")] // the US way: the comma is the decimal mark here, the dot dropped
    public void A_balance_keeps_only_what_an_amount_can_have(string typed, string shown)
    {
        var page = Open();

        Action(page, "Comida", "Editar");
        Fill(page, "Comida", balance: typed);

        page.WaitForAssertion(() => Assert.Equal(shown, page.Find(".mud-dialog .tree-item-balance input").GetAttribute("value")));
        Assert.Equal(shown is "" or "-", DialogButtonElement(page, "Guardar").HasAttribute("disabled"));
        Assert.DoesNotContain("Not a valid", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void A_balance_past_the_largest_amount_says_so_and_cant_be_saved()
    {
        var page = Open();
        page.Find(".tree-add-category").Click();

        Fill(page, "Viajes", balance: "9999999999999"); // 13 digits: one more than the largest amount has

        page.WaitForAssertion(() => Assert.Contains(RuleTexts.Amount, page.Find(".mud-dialog .tree-item-balance").TextContent, StringComparison.Ordinal));
        Assert.True(DialogButtonElement(page, "Agregar").HasAttribute("disabled"));
    }

    [Fact]
    public void A_negative_balance_reads_in_coral_and_a_positive_one_in_green()
    {
        var page = Open();
        page.Find(".tree-add-category").Click();

        Fill(page, "Viajes", balance: "-20000");

        page.WaitForAssertion(() => Assert.Contains("negative", page.Find(".mud-dialog .tree-item-balance").ClassList));
        Assert.Equal("-20.000", page.Find(".mud-dialog .tree-item-balance input").GetAttribute("value"));
        Assert.Equal("Lo que tenía disponible al empezar a registrar. Puede ser negativo: toca «−» o escribe un signo − al inicio.", page.Find(".mud-dialog .tree-item-balance-help").TextContent);
        Fill(page, "Viajes", balance: "20000");
        page.WaitForAssertion(() => Assert.DoesNotContain("negative", page.Find(".mud-dialog .tree-item-balance").ClassList));
    }

    [Fact]
    public void An_empty_balance_cant_be_saved_but_isnt_called_wrong()
    {
        var page = Open();

        Action(page, "Comida", "Editar");
        Fill(page, "Comida", balance: "");

        page.WaitForAssertion(() => Assert.True(DialogButtonElement(page, "Guardar").HasAttribute("disabled")));
        Assert.Null(page.Find(".mud-dialog .tree-item-balance").QuerySelector(".mud-input-error")); // the same in every amount field (AmountInput)
    }

    [Fact]
    public void A_name_left_empty_says_so_in_Spanish_once_saving_is_tried()
    {
        var page = Open();
        Action(page, "Comida", "Editar");

        Fill(page, "");
        page.Find(".mud-dialog .tree-item-name input").Blur();
        Assert.DoesNotContain("Escribe un nombre.", page.Find(".mud-dialog .tree-item-name").TextContent, StringComparison.Ordinal); // not on leaving the field
        DialogButton(page, "Guardar");

        page.WaitForAssertion(() => Assert.Contains("Escribe un nombre.", page.Find(".mud-dialog .tree-item-name").TextContent, StringComparison.Ordinal));
        Assert.DoesNotContain("Required", page.Markup, StringComparison.Ordinal);
        Assert.Empty(Api.To($"api/categories/{FoodId}", "PUT"));
    }

    [Fact]
    public void A_concept_s_empty_name_is_pointed_out_once_agregar_is_tried_too()
    {
        var page = Open();
        Expand(page, "Comida");
        page.FindAll(".tree-category")[0].QuerySelector(".tree-add-concept")!.Click();
        page.WaitForAssertion(() => page.Find(".mud-dialog"));
        Assert.Null(page.Find(".mud-dialog .tree-item-name input").GetAttribute("placeholder")); // the example is a category's

        DialogButton(page, "Agregar");

        page.WaitForAssertion(() => Assert.Contains("Escribe un nombre.", page.Find(".mud-dialog .tree-item-name").TextContent, StringComparison.Ordinal));
    }

    [Fact]
    public void While_the_dialog_saves_it_cant_save_twice_or_be_closed()
    {
        var release = Api.Hold($"api/categories/{FoodId}", "PUT");
        Api.Respond($"api/categories/{FoodId}", HttpStatusCode.NoContent, "PUT");
        var page = Open();
        Action(page, "Comida", "Editar");
        Fill(page, "Alimentación");

        DialogButton(page, "Guardar");
        page.WaitForAssertion(() => Assert.True(DialogButtonElement(page, "Guardar").HasAttribute("disabled")));
        page.Find(".mud-overlay-dialog").Click(); // tapped away while it saves: it stays open until the answer
        Assert.Single(page.FindAll(".mud-dialog"));
        release.SetResult();

        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".mud-dialog")));
        page.WaitForAssertion(() => Assert.Equal(2, Api.To("api/categories").Count())); // reloaded once it saved
        Assert.Single(Api.To($"api/categories/{FoodId}", "PUT"));
    }

    [Fact]
    public void A_save_that_gets_no_answer_keeps_the_dialog_to_try_again()
    {
        Api.TimesOut($"api/categories/{FoodId}", "PUT");
        var page = Open();
        Action(page, "Comida", "Editar");
        Fill(page, "Alimentación");

        DialogButton(page, "Guardar");

        page.WaitForAssertion(() => Assert.Contains("No se pudo guardar. Inténtalo de nuevo.", page.Find(".mud-dialog .general-error").TextContent, StringComparison.Ordinal));
    }

    [Fact]
    public void Mostrar_archivadas_turns_back_off_when_its_list_cant_load()
    {
        var page = Open();
        Api.FailOnce("api/categories", HttpStatusCode.InternalServerError);

        page.Find(".tree-show-archived input").Change(true);

        page.WaitForAssertion(() => Assert.Contains("No se pudo actualizar la lista", page.Markup, StringComparison.Ordinal));
        page.WaitForAssertion(() => Assert.Equal("false", page.Find(".tree-show-archived input").GetAttribute("aria-checked")));
        Assert.DoesNotContain(page.FindAll(".tree-category"), c => c.ClassList.Contains("archived"));
    }

    [Fact]
    public void The_switch_shows_what_is_on_screen_when_its_load_is_overtaken_by_one_that_fails()
    {
        var page = Open();
        var held = Api.Hold("api/categories");

        page.Find(".tree-show-archived input").Change(true);                                  // its load, held
        page.Find("button[aria-label='Actualizar']").Click();                              // a newer one, which fails
        Api.FailOnce("api/categories", HttpStatusCode.InternalServerError);
        Api.FailOnce("api/categories", HttpStatusCode.InternalServerError);
        held.SetResult();

        page.WaitForAssertion(() => Assert.Contains("No se pudo actualizar la lista", page.Markup, StringComparison.Ordinal));
        page.WaitForAssertion(() => Assert.Equal("false", page.Find(".tree-show-archived input").GetAttribute("aria-checked")));
    }

    [Fact]
    public void With_archived_items_shown_an_empty_tree_just_says_add_the_first()
    {
        var page = Open();
        Api.Answer("api/categories", new List<CategoryResponse>());

        page.Find(".tree-show-archived input").Change(true);

        page.WaitForAssertion(() => Assert.Equal("Todavía no hay categorías. Agrega la primera con «Nueva categoría».", page.Find(".empty").TextContent.Trim()));
    }

    [Fact]
    public void Only_the_newest_load_is_shown()
    {
        var page = Open();
        var release = Api.Hold("api/categories");

        page.Find("button[aria-label='Actualizar']").Click();                                    // an older load, held
        page.InvokeAsync(() => Services.GetRequiredService<AppFocus>().OnReturned());           // a newer one
        page.WaitForAssertion(() => Assert.Equal(3, Api.To("api/categories").Count()));
        Api.Answer("api/categories", new List<CategoryResponse> { Tree[1] });
        release.SetResult();

        page.WaitForAssertion(() => Assert.Equal(["Hogar"], page.FindAll(".tree-category h2").Select(h => h.TextContent)));
    }

    // ---- Helpers

    private IRenderedComponent<Routes> Navigate()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("/categories");
        return Render<Routes>();
    }

    [Fact]
    public void Each_card_says_what_it_holds_and_a_negative_balance_reads_in_coral()
    {
        var page = Open();

        Assert.Equal(["2 conceptos · 2 rubros", "1 concepto · 0 rubros"], page.FindAll(".tree-category-head .tree-count").Select(c => c.TextContent));

        Assert.Equal([false, true], page.FindAll(".tree-category .balance").Select(b => b.ClassList.Contains("negative")));
        Expand(page, "Comida");
        Assert.Equal(["2 rubros", "0 rubros"], page.FindAll(".tree-category")[0].QuerySelectorAll(".tree-concept .tree-count").Select(c => c.TextContent));
        Assert.Equal(["Categoría", "Concepto", "Rubro"], page.FindAll(".tree-legend span").Select(l => l.TextContent));
    }

    [Fact]
    public void Archived_concepts_and_rubros_are_left_out_of_the_counts()
    {
        Api.Answer("api/categories?includeArchived=true", new List<CategoryResponse>
        {
            new(HomeId, "Viajes", 0m, null,
            [
                new(Guid.CreateVersion7(), HomeId, "Vuelos", null, [new(Guid.CreateVersion7(), HomeId, "Tiquetes", null), new(Guid.CreateVersion7(), HomeId, "Viejo", Now)]),
                new(Guid.CreateVersion7(), HomeId, "Hoteles", Now, [new(Guid.CreateVersion7(), HomeId, "Noche", null)]),
            ], "#7FB2FF", CategoryKind.Fund),
        });
        var page = Open();

        page.Find(".tree-show-archived input").Change(true);

        page.WaitForAssertion(() => Assert.Equal(["1 concepto · 1 rubro"], page.FindAll(".tree-category-head .tree-count").Select(c => c.TextContent)));
        Expand(page, "Viajes");
        // «Vuelos» counts its active rubro; «Hoteles», archived, everything in it.
        Assert.Equal(["1 rubro", "1 rubro"], page.FindAll(".tree-concept .tree-count").Select(c => c.TextContent));
    }

    [Fact]
    public void An_archived_category_counts_everything_in_it()
    {
        Api.Answer("api/categories?includeArchived=true", new List<CategoryResponse>
        {
            new(HomeId, "Viejo", 0m, Now,
            [
                new(Guid.CreateVersion7(), HomeId, "Vuelos", Now, [new(Guid.CreateVersion7(), HomeId, "Tiquetes", Now), new(Guid.CreateVersion7(), HomeId, "Maletas", Now)]),
                new(Guid.CreateVersion7(), HomeId, "Hoteles", Now, [new(Guid.CreateVersion7(), HomeId, "Noche", Now)]),
            ], "#7FB2FF", CategoryKind.Fund),
        });
        var page = Open();

        page.Find(".tree-show-archived input").Change(true);

        page.WaitForAssertion(() => Assert.Equal(["2 conceptos · 3 rubros"], page.FindAll(".tree-category-head .tree-count").Select(c => c.TextContent))); // what it opens to
        Assert.Equal(["2 rubros", "1 rubro"], page.FindAll(".tree-concept .tree-count").Select(c => c.TextContent));
    }

    [Fact]
    public void With_every_colour_taken_a_new_category_is_offered_all_of_them()
    {
        Api.Answer("api/categories", new List<CategoryResponse>(
            Teddy.Domain.Categories.CategoryColors.Palette.Select((color, i) => new CategoryResponse(Guid.CreateVersion7(), $"Categoría {i}", 0m, null, [], color, CategoryKind.Spending))));
        var page = Open();

        page.Find(".tree-add-category").Click();

        page.WaitForAssertion(() => Assert.Equal(14, page.FindAll(".mud-dialog .swatch input[type=radio]").Count));
    }

    [Fact]
    public void A_negative_balance_edited_keeps_its_sign_and_the_minus_button_flips_it()
    {
        Api.Respond($"api/categories/{HomeId}", HttpStatusCode.NoContent, "PUT");
        var page = Open();
        Action(page, "Hogar", "Editar");
        page.WaitForAssertion(() => Assert.Equal("-20.000,5", page.Find(".mud-dialog .tree-item-balance input").GetAttribute("value")));
        Assert.Contains("negative", page.Find(".mud-dialog .tree-item-balance").ClassList);
        Assert.Equal("true", page.Find(".mud-dialog .money-sign").GetAttribute("aria-pressed"));

        page.Find(".mud-dialog .money-sign").Click(); // positive
        page.WaitForAssertion(() => Assert.Equal("20.000,5", page.Find(".mud-dialog .tree-item-balance input").GetAttribute("value")));
        Assert.Equal("false", page.Find(".mud-dialog .money-sign").GetAttribute("aria-pressed"));
        page.Find(".mud-dialog .money-sign").Click(); // negative again
        Fill(page, "Casa");
        DialogButton(page, "Guardar");

        page.WaitForAssertion(() => Assert.Single(Api.To($"api/categories/{HomeId}", "PUT")));
        Assert.Equal(-20_000.5m, Api.Body<CategoryRequest>(Api.To($"api/categories/{HomeId}", "PUT").Single()).OpeningBalance);
    }

    [Fact]
    public void One_category_is_open_at_a_time()
    {
        var page = Open();
        Expand(page, "Comida");

        Expand(page, "Hogar");

        page.WaitForAssertion(() => Assert.Equal([false, true], page.FindAll(".tree-category").Select(c => c.ClassList.Contains("mud-panel-expanded")))); // Comida closed
    }

    [Fact]
    public void Archivar_is_set_apart_and_on_phones_the_menu_says_what_it_acts_on()
    {
        var page = Open();

        page.FindAll("button[aria-label]").Single(b => b.GetAttribute("aria-label") == MenuLabel("Comida")).Click();

        page.WaitForAssertion(() => Assert.Equal("Comida", page.Find(".sheet-menu .sheet-menu-what").TextContent.Trim()));
        var items = page.FindAll(".sheet-menu .mud-menu-item, .sheet-menu .mud-divider").Select(i => i.ClassList.Contains("mud-divider") ? "—" : i.TextContent.Trim()).ToList();
        Assert.Equal(["Editar", "Subir", "Bajar", "—", "Archivar", "Cancelar"], items);
        Assert.Contains("warning", page.FindAll(".sheet-menu .mud-menu-item").Single(i => i.TextContent.Trim() == "Archivar").ClassList);
    }

    private IRenderedComponent<Routes> Open()
    {
        var page = Navigate();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll(".tree-category")));
        return page;
    }

    private static void Expand(IRenderedComponent<Routes> page, string category)
    {
        page.FindAll(".tree-category").Single(c => c.QuerySelector("h2")!.TextContent == category).QuerySelector(".mud-expand-panel-header")!.Click();
        page.WaitForAssertion(() => Assert.NotNull(page.FindAll(".tree-category").Single(c => c.QuerySelector("h2")!.TextContent == category).QuerySelector(".tree-concept, .tree-add-concept, .mud-expand-panel-content")));
    }

    private static string MenuLabel(string item) => $"Acciones de «{item}»";

    private static void Action(IRenderedComponent<Routes> page, string item, string action) => MenuAction(page, MenuLabel(item), action);

    private static void Fill(IRenderedComponent<Routes> page, string name, string? balance = null)
    {
        page.WaitForAssertion(() => page.Find(".mud-dialog .tree-item-name input"));
        page.Find(".mud-dialog .tree-item-name input").Input(name);
        if (balance is not null)
        {
            page.Find(".mud-dialog .tree-item-balance input").Input(balance); // read as typed: the amount to be saved shows at once
        }
    }

    private static void Choose(IRenderedComponent<Routes> page, string place) => Choose(page, "tree-item-parent", place);

    private static IEnumerable<string> Menu(IRenderedComponent<Routes> page) =>
        page.FindAll("nav a, .mud-nav-link").Select(a => a.TextContent.Trim());

    private const string OutsideIdName = "Comida";
    private const string MarketIdName = "Mercado";

    private static Guid IdOf(string name) => name switch
    {
        "Comida" => FoodId,
        "Hogar" => HomeId,
        "Mercado" => MarketId,
        "Restaurantes" => OutsideId,
        "Frutas" => FruitId,
        _ => MeatId,
    };
}
