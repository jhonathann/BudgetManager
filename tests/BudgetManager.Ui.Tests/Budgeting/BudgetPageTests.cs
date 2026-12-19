using System.Net;
using BudgetManager.Contracts.Auth;
using BudgetManager.Contracts.Budgeting;
using BudgetManager.Domain.Members;
using BudgetManager.Ui.Budgeting;
using BudgetManager.Ui.Shell;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace BudgetManager.Ui.Tests.Budgeting;

/// <summary>The budget screen (#23). Today is 13 December 2026 (UTC). Names and amounts are made up (D12).</summary>
public class BudgetPageTests : UiTestContext
{
    private static readonly MeResponse AdminMe = Member with { Role = MemberRole.Admin, DisplayName = "Admin" };
    private static readonly DateOnly December = new(2026, 12, 1);
    private static readonly AllocationResponse Home = new(Guid.CreateVersion7(), "Vivienda", false, 0.35m);
    private static readonly AllocationResponse Food = new(Guid.CreateVersion7(), "Comida", false, 0.3000m);
    private static readonly AllocationResponse Savings = new(Guid.CreateVersion7(), "Ahorro", false, 0.25m);
    private static readonly AllocationResponse Fun = new(Guid.CreateVersion7(), "Ocio", false, 0.1m);

    public BudgetPageTests()
    {
        Api.Answer("api/me", AdminMe);
        Api.Answer("api/allocations/2026-12", Month(December, from: December, income: 8_520_000m, Home, Food, Savings, Fun));
        Api.Answer("api/allocations/2026-11", Month(new(2026, 11, 1), from: new(2026, 11, 1), income: 0m, Home with { Share = 0.4m }, Food, Savings, Fun with { Share = 0.05m }));
    }

    // ---- Reading

    [Fact]
    public void Everyone_sees_each_categorys_share_in_percent_and_pesos_with_the_total()
    {
        Api.Answer("api/me", Member);

        var page = Open();

        Assert.Equal("Diciembre de 2026", page.Find(".month").TextContent);
        Assert.Equal("$ 8.520.000", Spaces(page.Find(".income").TextContent));
        Assert.Equal("Presupuesto de este mes.", page.Find(".source").TextContent);
        Assert.Equal(["Vivienda", "Comida", "Ahorro", "Ocio"], page.FindAll(".allocation-name").Select(e => e.TextContent));
        Assert.Equal(["35 %", "30 %", "25 %", "10 %"], page.FindAll(".allocation-percent").Select(e => Spaces(e.TextContent)));
        Assert.Equal(["$ 2.982.000", "$ 2.556.000", "$ 2.130.000", "$ 852.000"], page.FindAll(".allocation-pesos").Select(e => Spaces(e.TextContent)));
        Assert.Equal("100 %", Spaces(page.Find(".total").TextContent));
        Assert.Empty(page.FindAll(".not-whole, .edit-budget")); // a member reads it
        Assert.Contains(page.FindAll("nav a, .mud-nav-link"), a => a.TextContent.Trim() == "Presupuesto");
    }

    [Fact]
    public void A_month_that_follows_an_earlier_one_says_so_and_one_without_income_shows_no_pesos()
    {
        Api.Answer("api/allocations/2026-12", Month(December, from: new(2026, 11, 1), income: 0m, Home, Food, Savings, Fun));

        var page = Open();

        Assert.Equal("Sigue el presupuesto de noviembre de 2026.", page.Find(".source").TextContent);
        Assert.Empty(page.FindAll(".allocation-pesos"));
    }

    [Theory]
    [InlineData(true, "Todavía no hay un presupuesto guardado. Créalo con «Editar».")]
    [InlineData(false, "Todavía no hay un presupuesto guardado.")]
    public void A_month_before_any_budget_says_none_was_saved(bool admin, string text)
    {
        Api.Answer("api/me", admin ? AdminMe : Member);
        Api.Answer("api/allocations/2026-12", Month(December, from: null, income: 8_520_000m, Home with { Share = 0m }, Food with { Share = 0m }));

        var page = Open();

        Assert.Equal(text, page.Find(".source").TextContent);
    }

    [Theory]
    [InlineData(true, "Los porcentajes suman 90 %, no 100 %. Corrígelos con «Editar».")]
    [InlineData(false, "Los porcentajes suman 90 %, no 100 %.")]
    public void Shares_that_dont_add_up_to_100_are_pointed_out(bool admin, string text)
    {
        Api.Answer("api/me", admin ? AdminMe : Member);
        Api.Answer("api/allocations/2026-12", Month(December, from: December, income: 8_520_000m, Home, Food, Savings));

        var page = Open();

        Assert.Equal(text, Spaces(page.Find(".not-whole").TextContent.Trim()));
    }

    [Fact]
    public void An_archived_category_with_a_share_is_marked()
    {
        Api.Answer("api/allocations/2026-12", Month(December, from: December, income: 0m, Home with { Share = 0.7m }, new AllocationResponse(Guid.CreateVersion7(), "Viejo", true, 0.3m)));

        var page = Open();

        Assert.Contains("Archivado", page.FindAll(".allocation")[1].TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Without_categories_there_is_nothing_to_edit_yet()
    {
        Api.Answer("api/allocations/2026-12", Month(December, from: null, income: 0m));

        var page = Navigate();

        page.WaitForAssertion(() => Assert.Equal("Todavía no hay categorías. Quien administra el presupuesto las agrega en «Categorías».", page.Find(".empty").TextContent));
        Assert.True(page.Find(".edit-budget").HasAttribute("disabled"));
    }

    [Fact]
    public void A_budget_that_cannot_be_loaded_offers_to_retry()
    {
        Api.FailOnce("api/allocations/2026-12", HttpStatusCode.InternalServerError);
        var page = Navigate();
        page.WaitForAssertion(() => Assert.Contains("No se pudo cargar el presupuesto.", page.Markup, StringComparison.Ordinal));
        Assert.True(page.Find(".edit-budget").HasAttribute("disabled"));

        page.FindAll("button").Single(b => b.TextContent.Trim() == "Reintentar").Click();

        page.WaitForAssertion(() => Assert.Equal(4, page.FindAll(".allocation").Count));
    }

    [Fact]
    public void The_arrows_move_between_months_and_one_that_fails_keeps_the_month_shown()
    {
        var page = Open();
        Api.FailOnce("api/allocations/2026-11", HttpStatusCode.InternalServerError);

        page.Find("button[aria-label='Mes anterior']").Click();
        page.WaitForAssertion(() => Assert.Contains("No se pudo actualizar la lista", page.Markup, StringComparison.Ordinal));
        Assert.Equal("Diciembre de 2026", page.Find(".month").TextContent);
        page.Find("button[aria-label='Mes anterior']").Click(); // November again, not October

        page.WaitForAssertion(() => Assert.Equal("Noviembre de 2026", page.Find(".month").TextContent));
        Assert.Equal(["40 %", "30 %", "25 %", "5 %"], page.FindAll(".allocation-percent").Select(e => Spaces(e.TextContent)));
        Assert.Equal(2, Api.To("api/allocations/2026-11").Count());
    }

    [Fact]
    public void The_budget_reloads_when_the_app_comes_back_to_the_front_and_with_the_refresh_button()
    {
        var page = Open();

        page.InvokeAsync(() => Services.GetRequiredService<AppFocus>().OnReturned());
        page.WaitForAssertion(() => Assert.Equal(2, Api.To("api/allocations/2026-12").Count()));
        page.Find("button[aria-label='Actualizar']").Click();

        page.WaitForAssertion(() => Assert.Equal(3, Api.To("api/allocations/2026-12").Count()));
    }

    // ---- Editing

    [Fact]
    public void An_admin_edits_the_shares_seeing_pesos_and_the_total_as_they_type()
    {
        Api.Respond("api/allocations/2026-12", HttpStatusCode.NoContent, "PUT");
        var page = Open();

        page.Find(".edit-budget").Click();
        page.WaitForAssertion(() => Assert.Equal("Presupuesto de diciembre de 2026", page.Find(".mud-dialog-title").TextContent.Trim()));
        Assert.Equal(["35", "30", "25", "10"], page.FindAll(".mud-dialog .budget-percent input").Select(i => i.GetAttribute("value")));
        Assert.Equal("Total: 100 %", Spaces(page.Find(".mud-dialog .budget-total").TextContent));
        Percent(page, 0, "30");
        page.WaitForAssertion(() => Assert.Equal("Total: 95 %. Faltan 5 % por asignar.", Spaces(page.Find(".mud-dialog .budget-total").TextContent)));
        Assert.Contains("$ 2.556.000", Spaces(page.FindAll(".mud-dialog .budget-percent")[0].TextContent), StringComparison.Ordinal);
        Percent(page, 3, "20,5");
        page.WaitForAssertion(() => Assert.Equal("Total: 105,5 %. Sobran 5,5 %.", Spaces(page.Find(".mud-dialog .budget-total").TextContent)));
        DialogButton(page, "Guardar"); // not 100 %: a warning, not a rule

        page.WaitForAssertion(() => Assert.Single(Api.To("api/allocations/2026-12", "PUT")));
        var sent = Api.Body<AllocationMonthRequest>(Api.To("api/allocations/2026-12", "PUT").Single());
        Assert.Equal([(Home.CategoryId, 0.3m), (Food.CategoryId, 0.3m), (Savings.CategoryId, 0.25m), (Fun.CategoryId, 0.205m)], sent.Shares!.Select(s => (s.CategoryId!.Value, s.Share!.Value)));
        page.WaitForAssertion(() => Assert.Equal(2, Api.To("api/allocations/2026-12").Count())); // reloaded
        Assert.Empty(page.FindAll(".mud-dialog"));
    }

    [Theory]
    [InlineData("101", BudgetDialog.PercentRule)]
    [InlineData("-1", BudgetDialog.PercentRule)]
    [InlineData("12,345", BudgetDialog.PercentRule)]
    [InlineData("abc", "Escribe un porcentaje, por ejemplo 12,5.")]
    [InlineData("1.250,5", "Escribe un porcentaje, por ejemplo 12,5.")]
    public void A_percentage_that_breaks_the_rules_cant_be_saved(string typed, string message)
    {
        var page = Open();
        page.Find(".edit-budget").Click();

        Percent(page, 0, typed);

        page.WaitForAssertion(() => Assert.Contains(message, page.FindAll(".mud-dialog .budget-percent")[0].TextContent, StringComparison.Ordinal));
        Assert.True(DialogButtonElement(page, "Guardar").HasAttribute("disabled"));
    }

    [Fact]
    public void An_empty_percentage_cant_be_saved_but_isnt_called_wrong()
    {
        var page = Open();
        page.Find(".edit-budget").Click();

        Percent(page, 0, " ");

        page.WaitForAssertion(() => Assert.True(DialogButtonElement(page, "Guardar").HasAttribute("disabled")));
        Assert.Null(page.FindAll(".mud-dialog .budget-percent")[0].QuerySelector(".mud-input-error")); // as in every number field (AmountInput)
    }

    [Theory]
    [InlineData("2.5", "0.025")]   // a phone keyboard with only "."
    [InlineData("2,5", "0.025")]
    [InlineData(" 7 ", "0.07")]
    [InlineData("5%", "0.05")]
    [InlineData("5 %", "0.05")]
    [InlineData("7\u00A0", "0.07")]   // pasted from a spreadsheet
    public void A_percentage_takes_a_comma_or_a_dot_as_its_decimal_mark(string typed, string share)
    {
        Api.Respond("api/allocations/2026-12", HttpStatusCode.NoContent, "PUT");
        var page = Open();
        page.Find(".edit-budget").Click();

        Percent(page, 3, typed);
        DialogButton(page, "Guardar");

        page.WaitForAssertion(() => Assert.Single(Api.To("api/allocations/2026-12", "PUT")));
        Assert.Equal(decimal.Parse(share, System.Globalization.CultureInfo.InvariantCulture), Api.Body<AllocationMonthRequest>(Api.To("api/allocations/2026-12", "PUT").Single()).Shares![3].Share);
    }

    [Fact]
    public void What_was_typed_is_kept_as_it_is_even_after_leaving_the_field()
    {
        var page = Open();
        page.Find(".edit-budget").Click();

        Percent(page, 0, "12,345");
        page.FindAll(".mud-dialog .budget-percent input")[0].Blur();

        page.WaitForAssertion(() => Assert.Contains(BudgetDialog.PercentRule, page.FindAll(".mud-dialog .budget-percent")[0].TextContent, StringComparison.Ordinal));
        Assert.Equal("12,345", page.FindAll(".mud-dialog .budget-percent input")[0].GetAttribute("value")); // not rounded
        Assert.True(DialogButtonElement(page, "Guardar").HasAttribute("disabled"));
    }

    [Fact]
    public void The_dialog_says_later_months_without_their_own_budget_follow_it()
    {
        var page = Open();

        page.Find(".edit-budget").Click();

        page.WaitForAssertion(() => Assert.Equal("Los meses siguientes sin presupuesto propio seguirán este.", page.Find(".mud-dialog .budget-later").TextContent));
    }

    [Fact]
    public void After_saving_the_month_edited_is_shown_even_if_the_arrows_had_moved_on()
    {
        Api.Respond("api/allocations/2026-12", HttpStatusCode.NoContent, "PUT");
        var page = Open();
        var november = Api.Hold("api/allocations/2026-11");
        page.Find("button[aria-label='Mes anterior']").Click(); // November is loading; December still shown
        page.Find(".edit-budget").Click();
        november.SetResult();
        page.WaitForAssertion(() => Assert.Equal("Noviembre de 2026", page.Find(".month").TextContent)); // landed behind the dialog

        DialogButton(page, "Guardar");

        page.WaitForAssertion(() => Assert.Equal("Diciembre de 2026", page.Find(".month").TextContent));
        Assert.Equal("Presupuesto de este mes.", page.Find(".source").TextContent);
    }

    [Fact]
    public void Cancelling_after_the_arrows_moved_on_also_shows_the_month_edited()
    {
        var page = Open();
        var november = Api.Hold("api/allocations/2026-11");
        page.Find("button[aria-label='Mes anterior']").Click();
        page.Find(".edit-budget").Click();
        november.SetResult();
        page.WaitForAssertion(() => Assert.Equal("Noviembre de 2026", page.Find(".month").TextContent));

        DialogButton(page, "Cancelar");

        page.WaitForAssertion(() => Assert.Equal("Diciembre de 2026", page.Find(".month").TextContent));
    }

    [Fact]
    public void An_archived_categorys_share_with_decimals_is_kept_as_it_was()
    {
        Api.Respond("api/allocations/2026-12", HttpStatusCode.NoContent, "PUT");
        Api.Answer("api/allocations/2026-12", Month(December, from: December, income: 0m, Home with { Share = 0.6475m }, new AllocationResponse(Guid.CreateVersion7(), "Viejo", true, 0.3525m)));
        var page = Open();
        page.Find(".edit-budget").Click();
        page.WaitForAssertion(() => Assert.Equal("35,25", page.FindAll(".mud-dialog .budget-percent input")[1].GetAttribute("value")));

        DialogButton(page, "Guardar");

        page.WaitForAssertion(() => Assert.Single(Api.To("api/allocations/2026-12", "PUT")));
        Assert.Equal([0.6475m, 0.3525m], Api.Body<AllocationMonthRequest>(Api.To("api/allocations/2026-12", "PUT").Single()).Shares!.Select(s => s.Share!.Value));
    }

    [Fact]
    public void A_reload_behind_an_open_dialog_keeps_what_was_typed()
    {
        Api.Respond("api/allocations/2026-12", HttpStatusCode.NoContent, "PUT");
        var page = Open();
        page.Find(".edit-budget").Click();
        Percent(page, 0, "30");

        page.InvokeAsync(() => Services.GetRequiredService<AppFocus>().OnReturned()); // back from another app
        page.WaitForAssertion(() => Assert.Equal(2, Api.To("api/allocations/2026-12").Count()));

        Assert.Equal("30", page.FindAll(".mud-dialog .budget-percent input")[0].GetAttribute("value"));
        DialogButton(page, "Guardar");
        page.WaitForAssertion(() => Assert.Single(Api.To("api/allocations/2026-12", "PUT")));
        Assert.Equal(0.3m, Api.Body<AllocationMonthRequest>(Api.To("api/allocations/2026-12", "PUT").Single()).Shares![0].Share);
    }

    [Fact]
    public void A_huge_number_shows_its_own_error_and_counts_as_0_in_the_total()
    {
        var page = Open();
        page.Find(".edit-budget").Click();

        Percent(page, 0, "50000000000000000000000000000");
        Percent(page, 1, "50000000000000000000000000000"); // together they would overflow a decimal

        page.WaitForAssertion(() => Assert.Equal("Total: 35 %. Faltan 65 % por asignar.", Spaces(page.Find(".mud-dialog .budget-total").TextContent)));
        Assert.Contains(BudgetDialog.PercentRule, page.FindAll(".mud-dialog .budget-percent")[1].TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Shares_the_server_refuses_say_to_check_them_and_keep_the_dialog()
    {
        Api.Raw("api/allocations/2026-12", HttpStatusCode.BadRequest, FakeApi.Problem("shares"), "PUT");
        var page = Open();
        page.Find(".edit-budget").Click();

        DialogButton(page, "Guardar");

        page.WaitForAssertion(() => Assert.Contains("El servidor no aceptó estos porcentajes", page.Find(".mud-dialog .general-error").TextContent, StringComparison.Ordinal));
    }

    [Fact]
    public void An_archived_category_keeps_its_percentage_or_drops_to_0()
    {
        Api.Respond("api/allocations/2026-12", HttpStatusCode.NoContent, "PUT");
        var old = new AllocationResponse(Guid.CreateVersion7(), "Viejo", true, 0.3m);
        Api.Answer("api/allocations/2026-12", Month(December, from: December, income: 0m, Home with { Share = 0.7m }, old));
        var page = Open();
        page.Find(".edit-budget").Click();
        page.WaitForAssertion(() => Assert.NotNull(page.FindAll(".mud-dialog .budget-row")[1].QuerySelector(".archived-chip")));
        Assert.Null(page.FindAll(".mud-dialog .budget-row")[0].QuerySelector(".archived-chip"));
        Assert.Empty(page.FindAll(".mud-dialog .budget-percent")[0].QuerySelectorAll(".mud-input-helper-text"));

        Percent(page, 1, "20");
        page.WaitForAssertion(() => Assert.Contains(BudgetDialog.ArchivedRule, page.FindAll(".mud-dialog .budget-percent")[1].TextContent, StringComparison.Ordinal));
        Assert.True(DialogButtonElement(page, "Guardar").HasAttribute("disabled"));
        Percent(page, 0, "100");
        Percent(page, 1, "0");
        DialogButton(page, "Guardar");

        page.WaitForAssertion(() => Assert.Single(Api.To("api/allocations/2026-12", "PUT")));
        Assert.Equal([1m, 0m], Api.Body<AllocationMonthRequest>(Api.To("api/allocations/2026-12", "PUT").Single()).Shares!.Select(s => s.Share!.Value));
    }

    [Fact]
    public void While_it_saves_the_dialog_cant_save_twice_or_be_closed()
    {
        var release = Api.Hold("api/allocations/2026-12", "PUT");
        Api.Respond("api/allocations/2026-12", HttpStatusCode.NoContent, "PUT");
        var page = Open();
        page.Find(".edit-budget").Click();

        DialogButton(page, "Guardar");
        page.WaitForAssertion(() => Assert.True(DialogButtonElement(page, "Guardar").HasAttribute("disabled")));
        page.Find(".mud-overlay-dialog").Click(); // tapped away while it saves: it stays open
        Assert.Single(page.FindAll(".mud-dialog"));
        release.SetResult();

        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".mud-dialog")));
        Assert.Single(Api.To("api/allocations/2026-12", "PUT"));
    }

    [Fact]
    public void Categories_changed_while_editing_close_the_dialog_and_reload()
    {
        Api.Raw("api/allocations/2026-12", HttpStatusCode.Conflict, FakeApi.Problem("shares"), "PUT");
        var page = Open();
        page.Find(".edit-budget").Click();

        DialogButton(page, "Guardar");

        page.WaitForAssertion(() => Assert.Contains("Las categorías cambiaron mientras tanto", page.Markup, StringComparison.Ordinal));
        Assert.Empty(page.FindAll(".mud-dialog"));
        page.WaitForAssertion(() => Assert.Equal(2, Api.To("api/allocations/2026-12").Count()));
    }

    [Fact]
    public void A_save_that_gets_no_answer_keeps_the_dialog_to_try_again()
    {
        Api.TimesOut("api/allocations/2026-12", "PUT");
        var page = Open();
        page.Find(".edit-budget").Click();

        DialogButton(page, "Guardar");

        page.WaitForAssertion(() => Assert.Contains("No se pudo guardar el presupuesto. Inténtalo de nuevo.", page.Find(".mud-dialog .general-error").TextContent, StringComparison.Ordinal));
        Assert.Single(Api.To("api/allocations/2026-12")); // nothing reloaded yet
    }

    [Fact]
    public void An_admin_who_was_demoted_meanwhile_is_told_and_nothing_reloads()
    {
        Api.Respond("api/allocations/2026-12", HttpStatusCode.Forbidden, "PUT");
        var page = Open();
        page.Find(".edit-budget").Click();

        DialogButton(page, "Guardar");

        page.WaitForAssertion(() => Assert.Contains("Ya no puedes cambiar el presupuesto: tu rol cambió.", page.Markup, StringComparison.Ordinal));
        Assert.Empty(page.FindAll(".mud-dialog"));
        Assert.Single(Api.To("api/allocations/2026-12"));
    }

    [Fact]
    public void Cancelling_sends_nothing_and_reloads()
    {
        var page = Open();
        page.Find(".edit-budget").Click();

        DialogButton(page, "Cancelar");

        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".mud-dialog")));
        Assert.Empty(Api.To("api/allocations/2026-12", "PUT"));
        page.WaitForAssertion(() => Assert.Equal(2, Api.To("api/allocations/2026-12").Count()));
    }

    [Fact]
    public void Saving_a_month_before_the_budget_starts_asks_first()
    {
        Api.Answer("api/me", AdminMe);
        Api.Answer("api/allocations/2026-12", Month(December, from: null, income: 8_520_000m, Home with { Share = 0m }, Food with { Share = 0m }));
        Api.Answer("api/overview/2026-12", new MonthOverviewResponse(December, new(2027, 1, 1), 8_520_000m, []));
        Api.Respond("api/allocations/2026-12", HttpStatusCode.NoContent, "PUT");
        var page = Open();
        page.Find(".edit-budget").Click();
        Percent(page, 0, "100");

        DialogButton(page, "Guardar");
        page.WaitForAssertion(() => Assert.Contains(
            "El presupuesto empieza en enero de 2027. Guardar diciembre de 2026 lo adelanta: los saldos iniciales se aplicarán desde diciembre de 2026 y lo gastado desde entonces contará. No se puede deshacer.",
            page.Markup, StringComparison.Ordinal));
        page.FindAll(".mud-dialog button").Last(b => b.TextContent.Trim() == "Cancelar").Click();
        page.WaitForAssertion(() => Assert.Single(page.FindAll(".mud-dialog")));
        Assert.Empty(Api.To("api/allocations/2026-12", "PUT")); // not saved: the form stays open
        DialogButton(page, "Guardar");
        page.WaitForAssertion(() => Assert.Equal(2, page.FindAll(".mud-dialog").Count));
        page.FindAll(".mud-dialog")[^1].QuerySelectorAll("button").Single(b => b.TextContent.Trim() == "Guardar").Click();

        page.WaitForAssertion(() => Assert.Single(Api.To("api/allocations/2026-12", "PUT")));
    }

    [Theory]
    [InlineData(true)]   // the month has its own shares, or follows an earlier month: the start isn't asked for
    [InlineData(false)]  // no budget at all yet: the first one saved starts it, nothing to ask
    public void Saving_a_month_the_budget_already_covers_or_the_first_one_asks_nothing(bool covered)
    {
        Api.Answer("api/me", AdminMe);
        Api.Answer("api/allocations/2026-12", Month(December, from: covered ? new(2026, 11, 1) : null, income: 8_520_000m, Home with { Share = 0m }, Food with { Share = 0m }));
        Api.Answer("api/overview/2026-12", new MonthOverviewResponse(December, null, 8_520_000m, []));
        Api.Respond("api/allocations/2026-12", HttpStatusCode.NoContent, "PUT");
        var page = Open();
        page.Find(".edit-budget").Click();
        Percent(page, 0, "100");

        DialogButton(page, "Guardar");

        page.WaitForAssertion(() => Assert.Single(Api.To("api/allocations/2026-12", "PUT")));
        Assert.Equal(covered ? 0 : 1, Api.To("api/overview/2026-12").Count());
        Assert.DoesNotContain("No se puede deshacer", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void When_the_start_cant_be_checked_the_dialog_doesnt_open()
    {
        Api.Answer("api/me", AdminMe);
        Api.Answer("api/allocations/2026-12", Month(December, from: null, income: 8_520_000m, Home with { Share = 0m }));
        Api.Respond("api/overview/2026-12", HttpStatusCode.InternalServerError);
        var page = Open();

        page.Find(".edit-budget").Click();

        page.WaitForAssertion(() => Assert.Contains("No se pudo abrir el presupuesto. Inténtalo de nuevo.", page.Markup, StringComparison.Ordinal));
        Assert.Empty(page.FindAll(".mud-dialog"));
        Assert.False(page.Find(".edit-budget").HasAttribute("disabled")); // can be tried again
    }

    [Fact]
    public void While_the_start_is_checked_a_second_tap_opens_nothing_more()
    {
        Api.Answer("api/me", AdminMe);
        Api.Answer("api/allocations/2026-12", Month(December, from: null, income: 8_520_000m, Home with { Share = 0m }));
        Api.Answer("api/overview/2026-12", new MonthOverviewResponse(December, null, 8_520_000m, []));
        var hold = Api.Hold("api/overview/2026-12");
        var page = Open();

        page.Find(".edit-budget").Click();
        page.WaitForAssertion(() => Assert.True(page.Find(".edit-budget").HasAttribute("disabled")));
        hold.SetResult();

        page.WaitForAssertion(() => Assert.Single(page.FindAll(".mud-dialog")));
    }

    // ---- Helpers

    private static AllocationMonthResponse Month(DateOnly month, DateOnly? from, decimal income, params AllocationResponse[] categories) =>
        new(month, from, income, categories);

    private IRenderedComponent<Routes> Navigate()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("/budget");
        return Render<Routes>();
    }

    private IRenderedComponent<Routes> Open()
    {
        var page = Navigate();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll(".allocation")));
        return page;
    }

    private static void Percent(IRenderedComponent<Routes> page, int row, string typed)
    {
        page.WaitForAssertion(() => Assert.True(page.FindAll(".mud-dialog .budget-percent input").Count > row));
        page.FindAll(".mud-dialog .budget-percent input")[row].Input(typed);
    }
}
