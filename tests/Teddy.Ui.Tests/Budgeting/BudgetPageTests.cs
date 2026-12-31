using System.Net;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Teddy.Contracts.Auth;
using Teddy.Contracts.Budgeting;
using Teddy.Domain.Members;
using Teddy.Ui.Budgeting;
using Teddy.Ui.Shell;

namespace Teddy.Ui.Tests.Budgeting;

/// <summary>The budget screen (#23, redesigned in #91). Today is 13 December 2026 (UTC). Names and amounts are made up (D12).</summary>
public class BudgetPageTests : UiTestContext
{
    private static readonly MeResponse AdminMe = Member with { Role = MemberRole.Admin, DisplayName = "Admin" };
    private static readonly DateOnly December = new(2026, 12, 1);
    private static readonly AllocationResponse Home = new(Guid.CreateVersion7(), "Vivienda", false, 0.35m, "#5BD46A");
    private static readonly AllocationResponse Food = new(Guid.CreateVersion7(), "Comida", false, 0.3000m, "#F49AC1");
    private static readonly AllocationResponse Savings = new(Guid.CreateVersion7(), "Ahorro", false, 0.25m, "#A6EBAE");
    private static readonly AllocationResponse Fun = new(Guid.CreateVersion7(), "Ocio", false, 0.1m, "#7FB2FF");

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
        Assert.Equal("Presupuesto propio de este mes", page.Find(".budget-source").TextContent.Trim());
        Assert.Contains("own", page.Find(".budget-source").ClassList);
        Assert.Empty(page.FindAll(".budget-note")); // nothing to explain
        Assert.Equal(["Vivienda", "Comida", "Ahorro", "Ocio"], page.FindAll(".budget-name").Select(e => e.TextContent));
        Assert.Equal(["35 %", "30 %", "25 %", "10 %"], page.FindAll(".budget-share").Select(e => Spaces(e.TextContent)));
        Assert.Equal(["$ 2.982.000", "$ 2.556.000", "$ 2.130.000", "$ 852.000"], page.FindAll(".budget-pesos").Select(e => Spaces(e.TextContent)));
        Assert.Equal("100 %", Spaces(page.Find(".budget-total").TextContent));
        Assert.Equal("✓ Todo el ingreso está asignado", page.Find(".budget-status").TextContent);
        Assert.Contains("success", page.Find(".budget-status").ClassList);
        Assert.Empty(page.FindAll(".edit-budget")); // a member reads it
        Assert.Contains(page.FindAll("nav a, .mud-nav-link"), a => a.TextContent.Trim() == "Presupuesto");
    }

    [Fact]
    public void Each_category_shows_in_its_colour_with_a_bar_as_long_as_its_share()
    {
        Api.Answer("api/allocations/2026-12", Month(December, from: December, income: 8_520_000m, Home, Food with { Color = "#000000" }, Savings, Fun with { Share = 0m }));

        var page = Open();

        Assert.Equal(["--swatch: light-dark(#1E772C, #5BD46A)", null, "--swatch: light-dark(#4A7210, #A6EBAE)", "--swatch: light-dark(#1D5FD1, #7FB2FF)"], page.FindAll(".budget-row .category-dot").Select(d => d.GetAttribute("style")));
        Assert.Equal(
            ["width: 35%; --swatch: light-dark(#1E772C, #5BD46A)", "width: 30%", "width: 25%; --swatch: light-dark(#4A7210, #A6EBAE)", "width: 0%; --swatch: light-dark(#1D5FD1, #7FB2FF)"], // one not the palette's in the plain colour
            page.FindAll(".budget-row .meter-fill").Select(f => f.GetAttribute("style")));
        Assert.Equal( // the month's bar: the categories with a share, in their colours (one not the palette's in the plain one)
            ["--swatch: light-dark(#1E772C, #5BD46A); flex-grow: 38.889", "flex-grow: 33.333", "--swatch: light-dark(#4A7210, #A6EBAE); flex-grow: 27.778"],
            page.FindAll(".budget-shares .composition-segment").Select(s => s.GetAttribute("style")));
        Assert.Equal("Vivienda: 35 %", Spaces(page.FindAll(".budget-shares .composition-segment")[0].GetAttribute("title")!));
    }

    [Theory]
    [InlineData(true, "Diciembre de 2026 no tiene presupuesto propio, así que usa el de noviembre de 2026. Si lo editas, diciembre de 2026 tendrá el suyo.")]
    [InlineData(false, "Diciembre de 2026 no tiene presupuesto propio, así que usa el de noviembre de 2026.")]
    public void A_month_that_follows_an_earlier_one_says_so_and_one_without_income_shows_no_pesos(bool admin, string note)
    {
        Api.Answer("api/me", admin ? AdminMe : Member);
        Api.Answer("api/allocations/2026-12", Month(December, from: new(2026, 11, 1), income: 0m, Home, Food, Savings, Fun));

        var page = Open();

        Assert.Equal("Usando el presupuesto de noviembre de 2026", page.Find(".budget-source").TextContent.Trim());
        Assert.Contains("inherited", page.Find(".budget-source").ClassList);
        Assert.Equal(note, page.Find(".budget-note").TextContent.Trim());
        Assert.Empty(page.FindAll(".budget-pesos"));
    }

    [Theory]
    [InlineData(true, "Todavía no hay un presupuesto guardado. Créalo con «Editar presupuesto».")]
    [InlineData(false, "Todavía no hay un presupuesto guardado.")]
    public void A_month_before_any_budget_says_none_was_saved(bool admin, string text)
    {
        Api.Answer("api/me", admin ? AdminMe : Member);
        Api.Answer("api/allocations/2026-12", Month(December, from: null, income: 8_520_000m, Home with { Share = 0m }, Food with { Share = 0m }));

        var page = Open();

        Assert.Equal("Sin presupuesto guardado", page.Find(".budget-source").TextContent.Trim());
        Assert.Equal(text, page.Find(".budget-note").TextContent.Trim());
        Assert.Empty(page.FindAll(".budget-shares")); // nothing shared yet
    }

    [Theory]
    [InlineData(8_520_000, "Faltan 10 % por asignar ($ 852.000)")]
    [InlineData(0, "Faltan 10 % por asignar")] // no income yet: no pesos
    public void Shares_that_dont_add_up_to_100_are_pointed_out(int income, string text)
    {
        Api.Answer("api/allocations/2026-12", Month(December, from: December, income: income, Home, Food, Savings));

        var page = Open();

        Assert.Equal(text, Spaces(page.Find(".budget-status").TextContent));
        Assert.Contains("danger", page.Find(".budget-status").ClassList);
        Assert.Equal("90 %", Spaces(page.Find(".budget-total").TextContent));
    }

    [Fact]
    public void An_archived_category_with_a_share_is_marked()
    {
        Api.Answer("api/allocations/2026-12", Month(December, from: December, income: 0m, Home with { Share = 0.7m }, new AllocationResponse(Guid.CreateVersion7(), "Viejo", true, 0.3m, "#8FA3B8")));

        var page = Open();

        Assert.Contains("Archivado", page.FindAll(".budget-row")[1].TextContent, StringComparison.Ordinal);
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

        page.WaitForAssertion(() => Assert.Equal(4, page.FindAll(".budget-row").Count));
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
        Assert.Equal(["40 %", "30 %", "25 %", "5 %"], page.FindAll(".budget-share").Select(e => Spaces(e.TextContent)));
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
    public void An_admin_edits_the_shares_in_place_seeing_pesos_and_the_total_as_they_type()
    {
        Api.Respond("api/allocations/2026-12", HttpStatusCode.NoContent, "PUT");
        var page = Open();

        page.Find(".edit-budget").Click();
        page.WaitForAssertion(() => Assert.Equal("Editando diciembre de 2026. Los meses siguientes sin presupuesto propio seguirán este.", page.Find(".budget-editing-note").TextContent.Trim()));
        Assert.Empty(page.FindAll(".mud-dialog")); // in place
        Assert.Empty(page.FindAll(".edit-budget, .month")); // the month stays put meanwhile
        Assert.Equal(["35", "30", "25", "10"], page.FindAll(".budget-editor .budget-percent input").Select(i => i.GetAttribute("value")));
        Assert.Equal("✓ Todo el ingreso está asignado", page.Find(".budget-editor .budget-status").TextContent);
        Percent(page, 0, "30");
        page.WaitForAssertion(() => Assert.Equal("Faltan 5 % por asignar ($ 426.000)", Spaces(page.Find(".budget-editor .budget-status").TextContent)));
        Assert.Equal("$ 2.556.000", Spaces(page.FindAll(".budget-editor .budget-amount")[0].TextContent));
        Assert.Equal([true, false, false, false], page.FindAll(".budget-editor .budget-amount").Select(a => a.ClassList.Contains("changed"))); // what differs from what was saved
        Percent(page, 3, "20,5");
        page.WaitForAssertion(() => Assert.Equal("Te pasaste por 5,5 % ($ 468.600)", Spaces(page.Find(".budget-editor .budget-status").TextContent)));
        Assert.Equal("105,5 %", Spaces(page.Find(".budget-editor .budget-total").TextContent));
        Save(page); // not 100 %: a warning, not a rule

        page.WaitForAssertion(() => Assert.Single(Api.To("api/allocations/2026-12", "PUT")));
        var sent = Api.Body<AllocationMonthRequest>(Api.To("api/allocations/2026-12", "PUT").Single());
        Assert.Equal([(Home.CategoryId, 0.3m), (Food.CategoryId, 0.3m), (Savings.CategoryId, 0.25m), (Fun.CategoryId, 0.205m)], sent.Shares!.Select(s => (s.CategoryId!.Value, s.Share!.Value)));
        page.WaitForAssertion(() => Assert.Equal(2, Api.To("api/allocations/2026-12").Count())); // reloaded
        Assert.Empty(page.FindAll(".budget-editor"));
    }

    [Fact]
    public void Minus_and_plus_move_a_share_by_1_and_stop_at_0_and_100()
    {
        Api.Answer("api/allocations/2026-12", Month(December, from: December, income: 8_520_000m, Home with { Share = 0.995m }, Food with { Share = 0.005m }));
        var page = Open();
        page.Find(".edit-budget").Click();
        page.WaitForAssertion(() => Assert.Equal(2, page.FindAll(".budget-editor .budget-row").Count));

        Step(page, 0, "up"); // 99,5 → 100: no further
        Step(page, 1, "down"); // 0,5 → 0: no lower

        page.WaitForAssertion(() => Assert.Equal(["100", "0"], page.FindAll(".budget-editor .budget-percent input").Select(i => i.GetAttribute("value"))));
        Assert.True(page.FindAll(".budget-editor .budget-up")[0].HasAttribute("disabled"));
        Assert.True(page.FindAll(".budget-editor .budget-down")[1].HasAttribute("disabled"));
        Step(page, 1, "up");
        Step(page, 0, "down");
        page.WaitForAssertion(() => Assert.Equal(["99", "1"], page.FindAll(".budget-editor .budget-percent input").Select(i => i.GetAttribute("value"))));
        Percent(page, 1, "abc");
        Step(page, 1, "up"); // not a number: from 0
        page.WaitForAssertion(() => Assert.Equal("1", page.FindAll(".budget-editor .budget-percent input")[1].GetAttribute("value")));
    }

    [Fact]
    public void Minus_and_plus_keep_the_decimals_typed_and_step_from_a_value_out_of_range()
    {
        var page = Open();
        page.Find(".edit-budget").Click();

        Percent(page, 0, "12,5");
        Step(page, 0, "up");
        page.WaitForAssertion(() => Assert.Equal("13,5", page.FindAll(".budget-editor .budget-percent input")[0].GetAttribute("value")));
        Percent(page, 0, "12,345");
        Step(page, 0, "up"); // not rounded: it still shows its rule
        page.WaitForAssertion(() => Assert.Equal("13,345", page.FindAll(".budget-editor .budget-percent input")[0].GetAttribute("value")));
        Assert.Contains(BudgetEditor.PercentRule, page.FindAll(".budget-editor .budget-percent")[0].TextContent, StringComparison.Ordinal);
        Percent(page, 1, "150");
        Step(page, 1, "down"); // back within 0–100
        Percent(page, 2, "-5");
        Step(page, 2, "up");

        page.WaitForAssertion(() => Assert.Equal(["13,345", "100", "0"], page.FindAll(".budget-editor .budget-percent input").Take(3).Select(i => i.GetAttribute("value"))));
    }

    [Fact]
    public void An_archived_category_s_minus_drops_it_to_0_and_its_plus_puts_its_share_back()
    {
        var old = new AllocationResponse(Guid.CreateVersion7(), "Viejo", true, 0.3m, "#8FA3B8");
        Api.Answer("api/allocations/2026-12", Month(December, from: December, income: 0m, Home with { Share = 0.7m }, old));
        var page = Open();
        page.Find(".edit-budget").Click();
        page.WaitForAssertion(() => Assert.Equal(2, page.FindAll(".budget-editor .budget-row").Count));
        Assert.True(page.FindAll(".budget-editor .budget-up")[1].HasAttribute("disabled")); // already at its share

        Step(page, 1, "down");
        page.WaitForAssertion(() => Assert.Equal("0", page.FindAll(".budget-editor .budget-percent input")[1].GetAttribute("value")));
        Assert.Equal("Poner en 0 a Viejo", page.FindAll(".budget-editor .budget-down")[1].GetAttribute("aria-label"));
        Step(page, 1, "up");

        page.WaitForAssertion(() => Assert.Equal("30", page.FindAll(".budget-editor .budget-percent input")[1].GetAttribute("value")));
        Assert.Empty(page.FindAll(".budget-editor .budget-percent")[1].QuerySelectorAll(".mud-input-error")); // a value it keeps
    }

    [Fact]
    public void While_editing_the_month_s_bar_follows_what_is_typed()
    {
        var page = Open();
        page.Find(".edit-budget").Click();

        Percent(page, 0, "60");
        Percent(page, 1, "abc"); // can't be read: counts as 0

        page.WaitForAssertion(() => Assert.Equal(
            ["--swatch: light-dark(#1E772C, #5BD46A); flex-grow: 63.158", "--swatch: light-dark(#4A7210, #A6EBAE); flex-grow: 26.316", "--swatch: light-dark(#1D5FD1, #7FB2FF); flex-grow: 10.526"],
            page.FindAll(".budget-shares .composition-segment").Select(s => s.GetAttribute("style"))));
        page.Find(".budget-cancel").Click();
        page.WaitForAssertion(() => Assert.Equal(4, page.FindAll(".budget-shares .composition-segment").Count)); // back to what's saved
    }

    [Fact]
    public void An_error_from_saving_shows_with_the_buttons_and_goes_once_a_value_changes()
    {
        Api.TimesOut("api/allocations/2026-12", "PUT");
        var page = Open();
        page.Find(".edit-budget").Click();
        Save(page);
        page.WaitForAssertion(() => Assert.NotNull(page.Find(".budget-edit-actions .general-error"))); // pinned with them on phones

        Step(page, 0, "up");

        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".general-error")));
        Save(page);
        page.WaitForAssertion(() => Assert.NotNull(page.Find(".general-error")));
        Percent(page, 0, "20");
        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".general-error"))); // typing too
    }

    [Fact]
    public void Editing_a_month_that_uses_an_earlier_one_says_saving_gives_it_its_own()
    {
        Api.Answer("api/allocations/2026-12", Month(December, from: new(2026, 11, 1), income: 0m, Home, Food, Savings, Fun));
        var page = Open();

        page.Find(".edit-budget").Click();

        page.WaitForAssertion(() => Assert.Equal(
            "Al guardar, diciembre de 2026 tendrá su propio presupuesto y dejará de usar el de noviembre de 2026. Los meses siguientes sin presupuesto propio seguirán este.",
            page.Find(".budget-editing-note").TextContent.Trim()));
        Assert.Empty(page.FindAll(".budget-note")); // the view's note gives way to the editor's
    }

    [Theory]
    [InlineData("101", BudgetEditor.PercentRule)]
    [InlineData("-1", BudgetEditor.PercentRule)]
    [InlineData("12,345", BudgetEditor.PercentRule)]
    [InlineData("abc", "Escribe un porcentaje, por ejemplo 12,5.")]
    [InlineData("1.250,5", "Escribe un porcentaje, por ejemplo 12,5.")]
    public void A_percentage_that_breaks_the_rules_cant_be_saved(string typed, string message)
    {
        var page = Open();
        page.Find(".edit-budget").Click();

        Percent(page, 0, typed);

        page.WaitForAssertion(() => Assert.Contains(message, page.FindAll(".budget-editor .budget-percent")[0].TextContent, StringComparison.Ordinal));
        Assert.True(page.Find(".budget-save").HasAttribute("disabled"));
    }

    [Fact]
    public void An_empty_percentage_cant_be_saved_but_isnt_called_wrong()
    {
        var page = Open();
        page.Find(".edit-budget").Click();

        Percent(page, 0, " ");

        page.WaitForAssertion(() => Assert.True(page.Find(".budget-save").HasAttribute("disabled")));
        Assert.Null(page.FindAll(".budget-editor .budget-percent")[0].QuerySelector(".mud-input-error")); // as in every number field (AmountInput)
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
        Save(page);

        page.WaitForAssertion(() => Assert.Single(Api.To("api/allocations/2026-12", "PUT")));
        Assert.Equal(decimal.Parse(share, System.Globalization.CultureInfo.InvariantCulture), Api.Body<AllocationMonthRequest>(Api.To("api/allocations/2026-12", "PUT").Single()).Shares![3].Share);
    }

    [Fact]
    public void What_was_typed_is_kept_as_it_is_even_after_leaving_the_field()
    {
        var page = Open();
        page.Find(".edit-budget").Click();

        Percent(page, 0, "12,345");
        page.FindAll(".budget-editor .budget-percent input")[0].Blur();

        page.WaitForAssertion(() => Assert.Contains(BudgetEditor.PercentRule, page.FindAll(".budget-editor .budget-percent")[0].TextContent, StringComparison.Ordinal));
        Assert.Equal("12,345", page.FindAll(".budget-editor .budget-percent input")[0].GetAttribute("value")); // not rounded
        Assert.True(page.Find(".budget-save").HasAttribute("disabled"));
    }


    [Fact]
    public void After_saving_the_month_edited_is_shown_even_if_another_month_had_loaded_meanwhile()
    {
        Api.Respond("api/allocations/2026-12", HttpStatusCode.NoContent, "PUT");
        var page = Open();
        var november = Api.Hold("api/allocations/2026-11");
        page.Find("button[aria-label='Mes anterior']").Click(); // November is loading; December still shown
        page.Find(".edit-budget").Click();
        Land<BudgetPage>(page, november); // behind the editor, which keeps December

        page.WaitForAssertion(() => Assert.Contains("diciembre de 2026", page.Find(".budget-editing-note").TextContent, StringComparison.Ordinal));
        Save(page);

        page.WaitForAssertion(() => Assert.Equal("Diciembre de 2026", page.Find(".month").TextContent));
        Assert.Single(Api.To("api/allocations/2026-12", "PUT"));
    }

    [Fact]
    public void Cancelling_after_another_month_loaded_also_shows_the_month_edited()
    {
        var page = Open();
        var november = Api.Hold("api/allocations/2026-11");
        page.Find("button[aria-label='Mes anterior']").Click();
        page.Find(".edit-budget").Click();
        Land<BudgetPage>(page, november); // behind the editor

        ClickNow(page, ".budget-cancel");

        page.WaitForAssertion(() => Assert.Equal("Diciembre de 2026", page.Find(".month").TextContent));
    }

    [Fact]
    public void An_archived_categorys_share_with_decimals_is_kept_as_it_was()
    {
        Api.Respond("api/allocations/2026-12", HttpStatusCode.NoContent, "PUT");
        Api.Answer("api/allocations/2026-12", Month(December, from: December, income: 0m, Home with { Share = 0.6475m }, new AllocationResponse(Guid.CreateVersion7(), "Viejo", true, 0.3525m, "#8FA3B8")));
        var page = Open();
        page.Find(".edit-budget").Click();
        page.WaitForAssertion(() => Assert.Equal("35,25", page.FindAll(".budget-editor .budget-percent input")[1].GetAttribute("value")));

        Save(page);

        page.WaitForAssertion(() => Assert.Single(Api.To("api/allocations/2026-12", "PUT")));
        Assert.Equal([0.6475m, 0.3525m], Api.Body<AllocationMonthRequest>(Api.To("api/allocations/2026-12", "PUT").Single()).Shares!.Select(s => s.Share!.Value));
    }

    [Fact]
    public async Task Coming_back_to_the_app_while_editing_keeps_what_was_typed()
    {
        Api.Respond("api/allocations/2026-12", HttpStatusCode.NoContent, "PUT");
        var page = Open();
        page.Find(".edit-budget").Click();
        Percent(page, 0, "30");

        await page.InvokeAsync(() => Services.GetRequiredService<AppFocus>().OnReturned()); // back from another app: nothing reloads under the editor
        Assert.Single(Api.To("api/allocations/2026-12"));

        Assert.Equal("30", page.FindAll(".budget-editor .budget-percent input")[0].GetAttribute("value"));
        Save(page);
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

        page.WaitForAssertion(() => Assert.Equal("Faltan 65 % por asignar ($ 5.538.000)", Spaces(page.Find(".budget-editor .budget-status").TextContent)));
        Assert.Contains(BudgetEditor.PercentRule, page.FindAll(".budget-editor .budget-percent")[1].TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Shares_the_server_refuses_say_to_check_them_and_keep_editing()
    {
        Api.Raw("api/allocations/2026-12", HttpStatusCode.BadRequest, FakeApi.Problem("shares"), "PUT");
        var page = Open();
        page.Find(".edit-budget").Click();

        Save(page);

        page.WaitForAssertion(() => Assert.Contains("El servidor no aceptó estos porcentajes", page.Find(".budget-editor .general-error").TextContent, StringComparison.Ordinal));
    }

    [Fact]
    public void An_archived_category_keeps_its_percentage_or_drops_to_0()
    {
        Api.Respond("api/allocations/2026-12", HttpStatusCode.NoContent, "PUT");
        var old = new AllocationResponse(Guid.CreateVersion7(), "Viejo", true, 0.3m, "#8FA3B8");
        Api.Answer("api/allocations/2026-12", Month(December, from: December, income: 0m, Home with { Share = 0.7m }, old));
        var page = Open();
        page.Find(".edit-budget").Click();
        page.WaitForAssertion(() => Assert.NotNull(page.FindAll(".budget-editor .budget-row")[1].QuerySelector(".archived-chip")));
        Assert.Contains("tag", page.FindAll(".budget-editor .budget-row")[1].QuerySelector(".archived-chip")!.ClassList); // the grey tag
        Assert.Null(page.FindAll(".budget-editor .budget-row")[0].QuerySelector(".archived-chip"));
        Assert.Empty(page.FindAll(".budget-editor .budget-percent")[0].QuerySelectorAll(".mud-input-helper-text"));

        Percent(page, 1, "20");
        page.WaitForAssertion(() => Assert.Contains(BudgetEditor.ArchivedRule, page.FindAll(".budget-editor .budget-percent")[1].TextContent, StringComparison.Ordinal));
        Assert.True(page.Find(".budget-save").HasAttribute("disabled"));
        Percent(page, 0, "100");
        Percent(page, 1, "0");
        Save(page);

        page.WaitForAssertion(() => Assert.Single(Api.To("api/allocations/2026-12", "PUT")));
        Assert.Equal([1m, 0m], Api.Body<AllocationMonthRequest>(Api.To("api/allocations/2026-12", "PUT").Single()).Shares!.Select(s => s.Share!.Value));
    }

    [Fact]
    public void While_it_saves_it_cant_save_twice_or_be_cancelled()
    {
        var release = Api.Hold("api/allocations/2026-12", "PUT");
        Api.Respond("api/allocations/2026-12", HttpStatusCode.NoContent, "PUT");
        var page = Open();
        page.Find(".edit-budget").Click();

        Save(page);
        page.WaitForAssertion(() => Assert.True(page.Find(".budget-save").HasAttribute("disabled")));
        Assert.True(page.Find(".budget-cancel").HasAttribute("disabled"));
        Assert.All(page.FindAll(".budget-editor .budget-up, .budget-editor .budget-down"), b => Assert.True(b.HasAttribute("disabled")));
        release.SetResult();

        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".budget-editor")));
        Assert.Single(Api.To("api/allocations/2026-12", "PUT"));
    }

    [Fact]
    public void Categories_changed_while_editing_end_the_editing_and_reload()
    {
        Api.Raw("api/allocations/2026-12", HttpStatusCode.Conflict, FakeApi.Problem("shares"), "PUT");
        var page = Open();
        page.Find(".edit-budget").Click();

        Save(page);

        page.WaitForAssertion(() => Assert.Contains("Las categorías cambiaron mientras tanto", page.Markup, StringComparison.Ordinal));
        Assert.Empty(page.FindAll(".budget-editor"));
        page.WaitForAssertion(() => Assert.Equal(2, Api.To("api/allocations/2026-12").Count()));
    }

    [Fact]
    public void A_save_that_gets_no_answer_keeps_editing_to_try_again()
    {
        Api.TimesOut("api/allocations/2026-12", "PUT");
        var page = Open();
        page.Find(".edit-budget").Click();

        Save(page);

        page.WaitForAssertion(() => Assert.Contains("No se pudo guardar el presupuesto. Inténtalo de nuevo.", page.Find(".budget-editor .general-error").TextContent, StringComparison.Ordinal));
        Assert.Single(Api.To("api/allocations/2026-12")); // nothing reloaded yet
    }

    [Fact]
    public void An_admin_who_was_demoted_meanwhile_is_told_and_nothing_reloads()
    {
        Api.Respond("api/allocations/2026-12", HttpStatusCode.Forbidden, "PUT");
        var page = Open();
        page.Find(".edit-budget").Click();

        Save(page);

        page.WaitForAssertion(() => Assert.Contains("Ya no puedes cambiar el presupuesto: tu rol cambió.", page.Markup, StringComparison.Ordinal));
        Assert.Empty(page.FindAll(".budget-editor"));
        Assert.Single(Api.To("api/allocations/2026-12"));
    }

    [Fact]
    public void Cancelling_sends_nothing_and_reloads()
    {
        var page = Open();
        page.Find(".edit-budget").Click();

        page.Find(".budget-cancel").Click();

        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".budget-editor")));
        Assert.Empty(Api.To("api/allocations/2026-12", "PUT"));
        page.WaitForAssertion(() => Assert.Equal(2, Api.To("api/allocations/2026-12").Count()));
    }

    [Fact]
    public void Saving_a_month_before_the_budget_starts_asks_first()
    {
        Api.Answer("api/me", AdminMe);
        Api.Answer("api/allocations/2026-12", Month(December, from: null, income: 8_520_000m, Home with { Share = 0m }, Food with { Share = 0m }) with { BudgetStartsOn = new(2027, 1, 1) });
        Api.Respond("api/allocations/2026-12", HttpStatusCode.NoContent, "PUT");
        var page = Open();
        Assert.Equal("El presupuesto empieza en enero de 2027.", page.Find(".budget-note").TextContent.Trim());
        Assert.Equal("Antes del inicio del presupuesto", page.Find(".budget-source").TextContent.Trim()); // not «Sin presupuesto guardado»
        page.Find(".edit-budget").Click();
        Percent(page, 0, "100");

        Save(page);
        page.WaitForAssertion(() => Assert.Contains(
            "El presupuesto empieza en enero de 2027. Guardar diciembre de 2026 lo adelanta: los saldos iniciales se aplicarán desde diciembre de 2026 y lo gastado desde entonces contará. No se puede deshacer.",
            page.Markup, StringComparison.Ordinal));
        page.FindAll(".mud-dialog button").Last(b => b.TextContent.Trim() == "Cancelar").Click();
        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".mud-dialog")));
        Assert.Empty(Api.To("api/allocations/2026-12", "PUT")); // not saved: still editing
        Assert.NotEmpty(page.FindAll(".budget-editor"));
        Save(page);
        page.WaitForAssertion(() => Assert.Single(page.FindAll(".mud-dialog")));
        page.Find(".mud-dialog").QuerySelectorAll("button").Single(b => b.TextContent.Trim() == "Guardar").Click();

        page.WaitForAssertion(() => Assert.Single(Api.To("api/allocations/2026-12", "PUT")));
    }

    [Theory]
    [InlineData("2026-11")]  // the budget started earlier: this month is covered
    [InlineData("2026-12")]  // it starts this very month
    [InlineData(null)]       // no budget at all yet: the first one saved starts it
    public void Saving_a_month_that_doesnt_move_the_start_asks_nothing(string? start)
    {
        Api.Answer("api/me", AdminMe);
        DateOnly? startsOn = start is null ? null : DateOnly.ParseExact(start + "-01", "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        Api.Answer("api/allocations/2026-12", Month(December, from: startsOn, income: 8_520_000m, Home with { Share = 0m }, Food with { Share = 0m }) with { BudgetStartsOn = startsOn });
        Api.Respond("api/allocations/2026-12", HttpStatusCode.NoContent, "PUT");
        var page = Open();
        page.Find(".edit-budget").Click();
        Percent(page, 0, "100");

        Save(page);

        page.WaitForAssertion(() => Assert.Single(Api.To("api/allocations/2026-12", "PUT")));
        Assert.DoesNotContain("No se puede deshacer", page.Markup, StringComparison.Ordinal);
    }

    // ---- Helpers

    private static AllocationMonthResponse Month(DateOnly month, DateOnly? from, decimal income, params AllocationResponse[] categories) =>
        new(month, from, income, categories, BudgetStartsOn: from is null ? null : new(2026, 1, 1));


    [Fact]
    public async Task Nuevo_movimiento_from_outside_doesnt_take_the_budget_being_edited_away_but_does_once_it_closes()
    {
        // #126: the Android widget, with shares typed (or being saved) in place.
        var navigation = Services.GetRequiredService<NavigationManager>();
        var launch = Services.GetRequiredService<Teddy.Ui.Movements.NewMovementLaunch>();
        var page = Open();
        page.Find(".edit-budget").Click();
        page.WaitForAssertion(() => page.Find(".budget-editor"));

        await page.InvokeAsync(launch.Ask);

        Assert.Equal("/budget", new Uri(navigation.Uri).AbsolutePath);
        Assert.NotNull(page.Find(".budget-editor"));
        Assert.False(launch.Take()); // dropped, not kept for later

        page.Find(".budget-cancel").Click();
        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".budget-editor")));
        await page.InvokeAsync(launch.Ask);

        page.WaitForAssertion(() => Assert.Equal("/movements", new Uri(navigation.Uri).AbsolutePath));
    }

    [Fact]
    public void An_address_with_a_month_opens_on_it() // MonthScreen (#91): the rest of the address rules are in MonthScreenTests
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("/budget?mes=2026-11");

        var page = Render<Routes>();

        page.WaitForAssertion(() => Assert.Equal("Noviembre de 2026", page.Find(".month").TextContent));
    }

    private IRenderedComponent<Routes> Navigate()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("/budget");
        return Render<Routes>();
    }

    private IRenderedComponent<Routes> Open()
    {
        var page = Navigate();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll(".budget-row")));
        return page;
    }

    private static void Percent(IRenderedComponent<Routes> page, int row, string typed)
    {
        page.WaitForAssertion(() => Assert.True(page.FindAll(".budget-editor .budget-percent input").Count > row));
        page.FindAll(".budget-editor .budget-percent input")[row].Input(typed);
    }

    private static void Step(IRenderedComponent<Routes> page, int row, string direction) =>
        page.FindAll($".budget-editor .budget-{direction}")[row].Click();

    private static void Save(IRenderedComponent<Routes> page)
    {
        page.WaitForAssertion(() => page.Find(".budget-save"));
        ClickNow(page, ".budget-save");
    }
}
