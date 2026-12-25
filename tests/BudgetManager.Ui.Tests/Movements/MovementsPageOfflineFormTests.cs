using System.Net;
using System.Text.Json;
using BudgetManager.Contracts;
using BudgetManager.Contracts.Categories;
using BudgetManager.Contracts.Movements;
using BudgetManager.Ui.Movements;
using BudgetManager.Ui.Shell;
using Microsoft.Extensions.DependencyInjection;

namespace BudgetManager.Ui.Tests.Movements;

/// <summary>
/// Movimientos when the month can't load (D6, #110 part 3b): with the category tree (just loaded, or the one the device
/// keeps) the form still works, and what was kept on the device shows; without one, the screen offers to retry as before.
/// </summary>
public partial class MovementsPageTests
{
    private const string Failed = "No se pudieron cargar los movimientos.";

    private static MovementMonthResponse December => new(new(2026, 12, 1), 122_999.5m, [Groceries, GasBill, Lunch, Refund], []);

    private void Offline(bool treeToo = true)
    {
        Api.Unreachable(MonthPath("2026-12"));
        if (treeToo)
        {
            Api.Unreachable(TreePath);
            Api.Unreachable("api/members/names");
        }
    }

    private Task KeepTreeAsync(IReadOnlyList<CategoryResponse> tree) => new KeptTree(Memory).KeepAsync(tree);

    private IRenderedComponent<Routes> OpenOffline()
    {
        var page = Navigate();
        page.WaitForAssertion(() => page.Find(".offline-alert"));
        return page;
    }

    [Fact]
    public void A_month_that_cant_load_shows_what_failed_and_a_movement_can_still_be_logged_and_kept()
    {
        KeepsAnOutbox();
        Offline(treeToo: false); // the tree loads: the month alone failed
        Api.Unreachable("api/movements", "POST");
        var page = OpenOffline();

        Assert.Equal(Failed, page.Find(".offline-alert").TextContent.Trim());
        Assert.Empty(page.FindAll(".total")); // no total for a month that isn't here
        Assert.Empty(page.FindAll(".movement-search"));
        page.Find(".add-movement").Click();
        PickRubro(page, "tinto", "Tinto");
        Amount(page, "3000");
        DialogButton(page, "Agregar");

        page.WaitForAssertion(() => Assert.Equal(["Tinto"], Rows(page, "queued")));
        Assert.Contains(Kept, page.Markup, StringComparison.Ordinal);
        Assert.Single(Outbox.Queue);
    }

    [Fact]
    public async Task With_neither_the_month_nor_the_tree_it_uses_the_tree_the_device_keeps_with_no_recent_rubros()
    {
        await KeepTreeAsync(Tree);
        Offline();
        var page = OpenOffline();

        Assert.False(page.Find(".add-movement").HasAttribute("disabled"));
        page.Find(".add-movement").Click();
        page.WaitForAssertion(() => page.Find(".mud-dialog"));

        Assert.Empty(page.FindAll(".movement-recent button")); // «Recientes» comes with the month
        PickRubro(page, "tinto", "Tinto"); // from the tree kept
    }

    [Fact]
    public void With_no_tree_at_all_it_offers_to_retry_as_before()
    {
        Offline();
        var page = Navigate();

        page.WaitForAssertion(() => Assert.Contains(Failed, page.Markup, StringComparison.Ordinal));
        Assert.Empty(page.FindAll(".offline-alert"));
        Assert.True(page.Find(".add-movement").HasAttribute("disabled"));
    }

    [Fact]
    public void Each_load_keeps_the_tree_on_the_device_without_the_opening_balances()
    {
        Api.Answer(TreePath, Tree.Select(c => c with { OpeningBalance = 250_000m }).ToList());
        Open();

        var kept = JsonSerializer.Deserialize<List<CategoryResponse>>(Memory.Texts[KeptTree.Name], ContractJson.Options)!;

        Assert.Equal(Tree.Select(c => c.Id), kept.Select(c => c.Id));
        Assert.Equal(Tree.SelectMany(c => c.Concepts).SelectMany(c => c.Rubros), kept.SelectMany(c => c.Concepts).SelectMany(c => c.Rubros));
        Assert.All(kept, c => Assert.Equal(0m, c.OpeningBalance)); // an amount the form doesn't need stays off the device
    }

    public static TheoryData<string> NotWhole() =>
    [
        "{not json",
        "{}", // not a list
        "[{}]",
        "[null]",
        """[{"id":"0195f3a0-0000-7000-8000-000000000001","name":"Comida","openingBalance":0,"archivedAt":null,"concepts":[],"kind":"spending"}]""", // no colour
        """[{"id":"0195f3a0-0000-7000-8000-000000000001","name":"Comida","openingBalance":0,"archivedAt":null,"concepts":[null],"color":"#F49AC1","kind":"spending"}]""",
        """[{"id":"0195f3a0-0000-7000-8000-000000000001","name":"Comida","openingBalance":0,"archivedAt":null,"concepts":[{"id":"0195f3a0-0000-7000-8000-000000000002","categoryId":"0195f3a0-0000-7000-8000-000000000001","name":"Mercado","archivedAt":null,"rubros":[null]}],"color":"#F49AC1","kind":"spending"}]""",
        """[{"id":"0195f3a0-0000-7000-8000-000000000001","name":"Comida","openingBalance":0,"archivedAt":null,"concepts":[],"color":null,"kind":"spending"}]""",
        """[{"id":"0195f3a0-0000-7000-8000-000000000001","name":"Comida","openingBalance":0,"archivedAt":null,"concepts":[{"id":"00000000-0000-0000-0000-000000000000","categoryId":"0195f3a0-0000-7000-8000-000000000001","name":"Mercado","archivedAt":null,"rubros":[]}],"color":"#F49AC1","kind":"spending"}]""",
        """[{"id":"0195f3a0-0000-7000-8000-000000000001","name":"Comida","openingBalance":0,"archivedAt":null,"concepts":[{"id":"0195f3a0-0000-7000-8000-000000000002","categoryId":"0195f3a0-0000-7000-8000-000000000001","name":"Mercado","archivedAt":null,"rubros":[{"id":"00000000-0000-0000-0000-000000000000","conceptId":"0195f3a0-0000-7000-8000-000000000002","name":"Plaza","archivedAt":null}]}],"color":"#F49AC1","kind":"spending"}]""",
        """[{"id":"0195f3a0-0000-7000-8000-000000000001","name":"Comida","openingBalance":0,"archivedAt":null,"concepts":null,"color":"#F49AC1","kind":"spending"}]""",
        """[{"id":"0195f3a0-0000-7000-8000-000000000001","name":" ","openingBalance":0,"archivedAt":null,"concepts":[],"color":"#F49AC1","kind":"spending"}]""",
        """[{"id":"00000000-0000-0000-0000-000000000000","name":"Comida","openingBalance":0,"archivedAt":null,"concepts":[],"color":"#F49AC1","kind":"spending"}]""",
        """[{"id":"0195f3a0-0000-7000-8000-000000000001","name":"Comida","openingBalance":0,"archivedAt":null,"concepts":[{"id":"0195f3a0-0000-7000-8000-000000000002","categoryId":"0195f3a0-0000-7000-8000-000000000001","name":"Mercado","archivedAt":null,"rubros":[{"id":"0195f3a0-0000-7000-8000-000000000003","conceptId":"0195f3a0-0000-7000-8000-000000000002","name":"","archivedAt":null}]}],"color":"#F49AC1","kind":"spending"}]""",
    ];

    [Theory]
    [MemberData(nameof(NotWhole))]
    public void A_kept_tree_this_app_didnt_write_whole_is_none(string kept)
    {
        Memory.Texts[KeptTree.Name] = kept;
        Offline();
        var page = Navigate();

        page.WaitForAssertion(() => Assert.Contains(Failed, page.Markup, StringComparison.Ordinal));
        Assert.Empty(page.FindAll(".offline-alert"));
    }

    [Fact]
    public void A_month_already_on_screen_stays_when_a_reload_fails()
    {
        var page = Open();
        Offline();

        page.Find("button[aria-label='Actualizar']").Click();

        page.WaitForAssertion(() => Assert.Contains("No se pudo actualizar la lista", page.Markup, StringComparison.Ordinal));
        Assert.Equal(4, page.FindAll(".movement").Count);
        Assert.Empty(page.FindAll(".offline-alert"));
    }

    [Fact]
    public void Reintentar_loads_the_month_once_it_can()
    {
        Offline(treeToo: false);
        var page = OpenOffline();
        Api.Answer(MonthPath("2026-12"), December);

        page.Find(".offline-retry").Click();

        page.WaitForAssertion(() => Assert.Equal(4, page.FindAll(".movement").Count));
        Assert.Empty(page.FindAll(".offline-alert"));
    }

    [Fact]
    public void The_connection_coming_back_loads_a_month_that_couldnt()
    {
        Offline(treeToo: false);
        var page = OpenOffline();
        Api.Answer(MonthPath("2026-12"), December);

        Services.GetRequiredService<AppConnection>().OnBack();
        Clock.Advance(AppConnection.Settle);

        page.WaitForAssertion(() => Assert.Equal(4, page.FindAll(".movement").Count));
    }

    [Fact]
    public async Task The_connection_coming_back_leaves_a_month_on_screen_as_it_is()
    {
        Open();
        var asked = MonthsAsked().Count;

        Services.GetRequiredService<AppConnection>().OnBack();
        Clock.Advance(AppConnection.Settle);
        await Task.Delay(100, Xunit.TestContext.Current.CancellationToken); // time for a reload to be asked, were it to be

        Assert.Equal(asked, MonthsAsked().Count);
    }

    [Fact]
    public void The_phones_plus_opens_the_form_offline()
    {
        Offline(treeToo: false);
        var page = OpenOffline();

        page.Find(".shell-fab").Click();

        page.WaitForAssertion(() => page.Find(".mud-dialog"));
    }
}
