using BudgetManager.Contracts.Categories;
using BudgetManager.Contracts.Movements;
using BudgetManager.Ui.Auth;
using BudgetManager.Ui.Movements;
using BudgetManager.Ui.Shell;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace BudgetManager.Ui.Tests.Movements;

/// <summary>
/// Movimientos when the month can't load (D6, #110 part 3b): with the category tree (just loaded, or the one the device
/// keeps) the form still works, and what was kept on the device shows, with the chips and the search; without one, the
/// screen offers to retry as before. Either way it loads again by itself when the connection comes back.
/// </summary>
public partial class MovementsPageTests
{
    private const string Failed = "No se pudieron cargar los movimientos.";

    private static MovementMonthResponse December => new(new(2026, 12, 1), 122_999.5m, [Groceries, GasBill, Lunch, Refund], []);

    // The month (and, unless treeToo is false, the tree and the names) without an answer.
    private void MonthUnreachable(bool treeToo = true, string month = "2026-12")
    {
        Api.Unreachable(MonthPath(month));
        if (treeToo)
        {
            Api.Unreachable(TreePath);
            Api.Unreachable("api/members/names");
        }
    }

    private void KeepTree(IReadOnlyList<CategoryResponse> tree) => Memory.Texts[KeptTree.TreeMemory] = KeptText.Write(tree);

    private IRenderedComponent<Routes> OpenWithoutMonth(string address = "/movements")
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(address);
        var page = Render<Routes>();
        page.WaitForAssertion(() => page.Find(".month-failed"));
        return page;
    }

    private void ConnectionSettles()
    {
        Services.GetRequiredService<AppConnection>().OnBack();
        Clock.Advance(AppConnection.Settle);
    }

    [Fact]
    public void A_month_that_cant_load_shows_what_failed_and_a_movement_can_still_be_logged_and_kept()
    {
        KeepsAnOutbox();
        MonthUnreachable(treeToo: false); // the tree loads: the month alone failed
        Api.Unreachable("api/movements", "POST");
        var page = OpenWithoutMonth();

        Assert.Equal(Failed, page.Find(".month-failed .mud-alert").TextContent.Trim());
        Assert.Empty(page.FindAll(".total")); // no total for a month that isn't here
        Assert.DoesNotContain("No hay movimientos en este mes", page.Markup, StringComparison.Ordinal);
        page.Find(".add-movement").Click();
        PickRubro(page, "tinto", "Tinto");
        Amount(page, "3000");
        DialogButton(page, "Agregar");

        page.WaitForAssertion(() => Assert.Equal(["Tinto"], Rows(page, "queued")));
        Assert.Contains(Kept, page.Markup, StringComparison.Ordinal);
        Assert.Single(Outbox.Queue);
    }

    [Fact]
    public void With_neither_the_month_nor_the_tree_it_uses_the_tree_the_device_keeps_with_no_recent_rubros()
    {
        KeepTree(Tree);
        MonthUnreachable();
        var page = OpenWithoutMonth();

        Assert.False(page.Find(".add-movement").HasAttribute("disabled"));
        page.Find(".add-movement").Click();
        page.WaitForAssertion(() => page.Find(".mud-dialog"));

        Assert.Empty(page.FindAll(".movement-recent button")); // «Recientes» comes with the month
        PickRubro(page, "tinto", "Tinto"); // from the tree kept
    }

    [Fact]
    public void With_no_tree_at_all_or_none_whole_it_offers_to_retry_as_before()
    {
        Memory.Texts[KeptTree.TreeMemory] = "{not json";
        MonthUnreachable();
        var page = Navigate();

        page.WaitForAssertion(() => Assert.Contains(Failed, page.Markup, StringComparison.Ordinal));
        Assert.Empty(page.FindAll(".month-failed"));
        Assert.True(page.Find(".add-movement").HasAttribute("disabled"));
    }

    [Fact]
    public void Each_load_keeps_the_tree_on_the_device()
    {
        Open();

        Assert.True(Memory.Texts.ContainsKey(KeptTree.TreeMemory));
    }

    [Fact]
    public async Task A_tree_that_answers_after_signing_out_is_not_kept()
    {
        var tree = Api.Hold(TreePath);
        var page = Navigate();
        page.WaitForAssertion(() => Assert.Single(Api.To(TreePath)));
        Auth.Setup<int>("signOut", _ => true).SetResult(204);

        Assert.True(await Session.SignOutAsync());
        tree.SetResult(); // the load answers after the device signed out

        page.WaitForAssertion(() => Assert.Equal(SessionState.SignedOut, Session.State));
        await Task.Delay(50, Xunit.TestContext.Current.CancellationToken);
        Assert.Empty(Memory.Texts);
    }

    [Fact]
    public async Task The_chips_and_the_search_show_without_the_month_so_a_filter_from_the_address_can_be_cleared()
    {
        KeepsAnOutbox();
        await Outbox.QueueAsync(Request(Plaza, new(2026, 12, 13), 9_000m), AnaId, Now); // Comida
        await Outbox.QueueAsync(Request(Energia, new(2026, 12, 12), 80_000m), AnaId, Now); // Hogar
        MonthUnreachable(treeToo: false);
        var page = OpenWithoutMonth($"/movements?categoria={Tree[0].Id}"); // Inicio's «Ver movimientos de Comida»

        Assert.Equal(["Plaza"], Rows(page, "queued"));
        Assert.Equal("true", page.FindAll(".movement-chips .chip").Single(c => c.TextContent == Tree[0].Name).GetAttribute("aria-pressed"));
        page.FindAll(".movement-chips .chip").Single(c => c.TextContent == "Todas").Click();

        page.WaitForAssertion(() => Assert.Equal(["Plaza", "Energía"], Rows(page, "queued")));
        Assert.NotEmpty(page.FindAll(".movement-search"));
    }

    [Fact]
    public async Task Without_the_months_each_month_shows_what_was_kept_for_it()
    {
        KeepsAnOutbox();
        await Outbox.QueueAsync(Request(Tinto, new(2026, 12, 13), 3_000m), AnaId, Now);
        await Outbox.QueueAsync(Request(Plaza, new(2026, 11, 20), 9_000m), AnaId, Now);
        MonthUnreachable(treeToo: false);
        MonthUnreachable(treeToo: false, month: "2026-11");
        var page = OpenWithoutMonth();

        Arrow(page, "Mes anterior");

        page.WaitForAssertion(() => Assert.Equal("Noviembre de 2026", page.Find(".month").TextContent));
        page.WaitForAssertion(() => Assert.Equal(["Plaza"], Rows(page, "queued")));
        Assert.DoesNotContain("No se pudo actualizar la lista", page.Markup, StringComparison.Ordinal); // nothing real was there to keep
    }

    [Fact]
    public async Task Moving_from_a_month_on_screen_to_one_that_cant_load_shows_it_without_its_data()
    {
        KeepsAnOutbox();
        await Outbox.QueueAsync(Request(Plaza, new(2026, 11, 20), 9_000m), AnaId, Now);
        var page = Open(); // December, loaded
        MonthUnreachable(treeToo: false, month: "2026-11");

        Arrow(page, "Mes anterior");

        page.WaitForAssertion(() => page.Find(".month-failed"));
        Assert.Equal("Noviembre de 2026", page.Find(".month").TextContent);
        Assert.Equal(["Plaza"], Rows(page, "queued"));
    }

    [Fact]
    public void A_movement_kept_for_today_while_the_old_month_shows_appears_in_todays_month()
    {
        KeepsAnOutbox();
        Api.Unreachable("api/movements", "POST");
        var page = Open(); // December, left open
        Clock.SetUtcNow(new DateTimeOffset(2027, 1, 2, 9, 0, 0, TimeSpan.Zero));
        MonthUnreachable(treeToo: false, month: "2027-01"); // January can't load yet

        page.Find(".add-movement").Click();
        PickRubro(page, "tinto", "Tinto");
        Amount(page, "3000");
        DialogButton(page, "Agregar");

        page.WaitForAssertion(() => Assert.Equal("Enero de 2027", page.Find(".month").TextContent));
        page.WaitForAssertion(() => Assert.Equal(["Tinto"], Rows(page, "queued")));
        Assert.NotEmpty(page.FindAll(".month-failed"));
    }

    [Fact]
    public async Task Without_the_month_a_filter_that_hides_every_kept_movement_says_so()
    {
        KeepsAnOutbox();
        await Outbox.QueueAsync(Request(Energia, new(2026, 12, 12), 80_000m), AnaId, Now); // Hogar
        MonthUnreachable(treeToo: false);
        var page = OpenWithoutMonth($"/movements?categoria={Tree[0].Id}"); // Comida

        Assert.Empty(Rows(page, "queued"));
        Assert.Equal("Ningún movimiento coincide.", page.Find(".empty").TextContent);
    }

    [Fact]
    public void The_connection_coming_back_during_a_first_load_tries_again_too()
    {
        Api.Hold(MonthPath("2026-12"));
        var page = Navigate();
        page.WaitForAssertion(() => Assert.Single(MonthsAsked()));

        ConnectionSettles();

        page.WaitForAssertion(() => Assert.Equal(2, MonthsAsked().Count)); // that load may fail: the newest answer stands
    }

    [Fact]
    public void A_month_already_on_screen_stays_when_a_reload_fails()
    {
        var page = Open();
        MonthUnreachable();

        page.Find("button[aria-label='Actualizar']").Click();

        page.WaitForAssertion(() => Assert.Contains("No se pudo actualizar la lista", page.Markup, StringComparison.Ordinal));
        Assert.Equal(4, page.FindAll(".movement").Count);
        Assert.Empty(page.FindAll(".month-failed"));
    }

    [Fact]
    public async Task A_month_that_loads_while_the_tree_doesnt_leaves_what_was_kept_showing()
    {
        KeepsAnOutbox();
        var tinto = Request(Tinto, new(2026, 12, 13), 3_000m);
        await Outbox.QueueAsync(tinto, AnaId, Now);
        MonthUnreachable(treeToo: false);
        var page = OpenWithoutMonth();
        Api.Answer(MonthPath("2026-12"), December with { Movements = [.. December.Movements, SavedAs(tinto)] }); // sent meanwhile
        Api.Unreachable(TreePath);

        page.Find(".month-failed button").Click();

        page.WaitForAssertion(() => Assert.Contains("No se pudo actualizar la lista", page.Markup, StringComparison.Ordinal));
        Assert.Equal(["Tinto"], Rows(page, "queued")); // not taken out of what shows before its month does
    }

    [Fact]
    public void Reintentar_loads_the_month_once_it_can()
    {
        MonthUnreachable(treeToo: false);
        var page = OpenWithoutMonth();
        Api.Answer(MonthPath("2026-12"), December);

        page.Find(".month-failed button").Click();

        page.WaitForAssertion(() => Assert.Equal(4, page.FindAll(".movement").Count));
        Assert.Empty(page.FindAll(".month-failed"));
    }

    [Theory]
    [InlineData(true)] // shown without the month
    [InlineData(false)] // no tree: only «Reintentar»
    public void The_connection_coming_back_loads_a_month_that_couldnt(bool withTree)
    {
        MonthUnreachable(treeToo: !withTree);
        var page = Navigate();
        page.WaitForAssertion(() => Assert.Contains(Failed, page.Markup, StringComparison.Ordinal));
        Api.Answer(MonthPath("2026-12"), December);
        Api.Answer(TreePath, Tree);
        Api.Answer("api/members/names", Family);

        ConnectionSettles();

        page.WaitForAssertion(() => Assert.Equal(4, page.FindAll(".movement").Count));
    }

    [Fact]
    public async Task The_connection_coming_back_leaves_a_month_on_screen_as_it_is()
    {
        Open();
        var asked = MonthsAsked().Count;

        ConnectionSettles();
        await Task.Delay(100, Xunit.TestContext.Current.CancellationToken); // time for a reload to be asked, were it to be

        Assert.Equal(asked, MonthsAsked().Count);
    }

    [Fact]
    public void The_phones_plus_opens_the_form_without_the_month()
    {
        MonthUnreachable(treeToo: false);
        var page = OpenWithoutMonth();

        page.Find(".shell-fab").Click();

        page.WaitForAssertion(() => page.Find(".mud-dialog"));
    }

    [Fact]
    public void Following_the_date_a_new_movement_starts_on_today_even_while_the_old_month_shows()
    {
        var page = Open(); // December, left open
        Clock.SetUtcNow(new DateTimeOffset(2027, 1, 2, 9, 0, 0, TimeSpan.Zero));
        MonthUnreachable(treeToo: false, month: "2027-01"); // January can't load yet: December stays

        page.Find(".add-movement").Click();

        page.WaitForAssertion(() => Assert.Equal("Sábado 02/01/2027", Day(page)));
    }
}
