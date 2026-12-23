using System.Net;
using BudgetManager.Contracts.Auth;
using BudgetManager.Contracts.Budgeting;
using BudgetManager.Domain.Budgeting;
using BudgetManager.Ui.Budgeting;
using BudgetManager.Ui.Shell;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace BudgetManager.Ui.Tests.Budgeting;

/// <summary>The income screen (#22). Today is 13 December 2026 (UTC). Names and amounts are made up (D12).</summary>
public class IncomePageTests : UiTestContext
{
    private static readonly Guid AnaId = Member.MemberId; // signed in
    private static readonly Guid LuisId = Guid.CreateVersion7();
    private static readonly Guid MartaId = Guid.CreateVersion7(); // deactivated
    private static readonly IncomeEntryResponse LuisSalary = Entry(LuisId, IncomeKind.Salary, new(2026, 12, 1), 3_900_000m, null, AnaId);
    private static readonly IncomeEntryResponse AnaSalary = Entry(AnaId, IncomeKind.Salary, new(2026, 12, 15), 4_500_000m, null, AnaId);
    private static readonly IncomeEntryResponse Interest = Entry(null, IncomeKind.Other, new(2026, 12, 31), 120_000.5m, "Intereses", LuisId);
    private static readonly IncomeEntryResponse MartaBonus = Entry(MartaId, IncomeKind.Bonus, new(2026, 11, 30), 850_000m, null, LuisId);

    private static readonly List<FamilyMemberResponse> Family = [new(AnaId, "Ana", true, "#5BD46A"), new(LuisId, "Luis", true, "#B69CFF"), new(MartaId, "Marta", false, "#7FB2FF")];

    public IncomePageTests()
    {
        Api.Answer("api/members/names", Family);
        Api.Answer(MonthPath("2026-12"), new IncomeMonthResponse(new(2026, 12, 1), 8_520_000.5m, [LuisSalary, AnaSalary, Interest]));
        Api.Answer(MonthPath("2026-11"), new IncomeMonthResponse(new(2026, 11, 1), 850_000m, [MartaBonus]));
    }

    // ---- Reading

    [Fact]
    public void Everyone_sees_this_months_income_in_order_with_its_total()
    {
        var page = Open();

        Assert.Equal("Diciembre de 2026", page.Find(".month").TextContent);
        Assert.Equal("$ 8.520.001", Spaces(page.Find(".total").TextContent));
        Assert.Equal(["Salario · Luis", "Salario · Ana", "Otro · Hogar"], page.FindAll(".entry-what").Select(e => e.TextContent));
        Assert.Equal(["1 dic", "15 dic", "31 dic"], page.FindAll(".entry-day").Select(e => e.TextContent));
        Assert.Equal(["$ 3.900.000", "$ 4.500.000", "$ 120.001"], page.FindAll(".entry-amount").Select(e => Spaces(e.TextContent)));
        Assert.Equal(["Intereses"], page.FindAll(".entry-note").Select(e => e.TextContent));
        Assert.Contains(page.FindAll("nav a, .mud-nav-link"), a => a.TextContent.Trim() == "Ingresos"); // in everyone's menu
    }

    [Fact]
    public void A_month_without_income_says_how_to_add_some()
    {
        Api.Answer(MonthPath("2026-12"), new IncomeMonthResponse(new(2026, 12, 1), 0m, []));

        var page = Open();

        Assert.Equal("No hay ingresos en este mes. Agrega uno con «Ingreso».", page.Find(".empty").TextContent.Trim());
        Assert.Equal("$ 0", Spaces(page.Find(".total").TextContent));
    }

    [Theory]
    [InlineData("income")]
    [InlineData("names")]
    public void Income_that_cannot_be_loaded_offers_to_retry(string failing)
    {
        Api.FailOnce(failing == "income" ? MonthPath("2026-12") : "api/members/names", HttpStatusCode.InternalServerError);
        var page = Navigate();
        page.WaitForAssertion(() => Assert.Contains("No se pudieron cargar los ingresos.", page.Markup, StringComparison.Ordinal));
        Assert.True(page.Find(".add-income").HasAttribute("disabled")); // nothing to add to yet

        page.FindAll("button").Single(b => b.TextContent.Trim() == "Reintentar").Click();

        page.WaitForAssertion(() => Assert.Equal(3, page.FindAll(".entry").Count));
    }

    [Fact]
    public void The_arrows_move_between_months()
    {
        var page = Open();

        Arrow(page, "Mes anterior");
        page.WaitForAssertion(() => Assert.Equal("Noviembre de 2026", page.Find(".month").TextContent));
        Assert.Equal(["Bonificación · Marta"], page.FindAll(".entry-what").Select(e => e.TextContent)); // a member deactivated since keeps their income
        Arrow(page, "Mes siguiente");

        page.WaitForAssertion(() => Assert.Equal("Diciembre de 2026", page.Find(".month").TextContent));
        Assert.Equal([MonthPath("2026-12"), MonthPath("2026-11"), MonthPath("2026-12")], MonthsAsked());
    }

    [Fact]
    public void A_month_that_cannot_be_loaded_keeps_the_one_shown_and_the_arrows_move_from_it()
    {
        var page = Open();
        Api.FailOnce(MonthPath("2026-11"), HttpStatusCode.InternalServerError);

        Arrow(page, "Mes anterior");
        page.WaitForAssertion(() => Assert.Contains("No se pudo actualizar la lista", page.Markup, StringComparison.Ordinal));
        Assert.Equal("Diciembre de 2026", page.Find(".month").TextContent);
        Arrow(page, "Mes anterior"); // November again, not October

        page.WaitForAssertion(() => Assert.Equal("Noviembre de 2026", page.Find(".month").TextContent));
        Assert.Equal([MonthPath("2026-12"), MonthPath("2026-11"), MonthPath("2026-11")], MonthsAsked());
    }

    [Fact]
    public void A_month_overtaken_by_one_that_fails_leaves_the_arrows_on_the_month_shown()
    {
        var page = Open();
        var november = Api.Hold(MonthPath("2026-11"));
        Api.FailOnce(MonthPath("2026-12"), HttpStatusCode.InternalServerError);

        Arrow(page, "Mes anterior");                      // November, held
        Arrow(page, "Mes siguiente");                     // December again, newer, and it fails
        page.WaitForAssertion(() => Assert.Contains("No se pudo actualizar la lista", page.Markup, StringComparison.Ordinal));
        november.SetResult();                             // too late: not shown
        Arrow(page, "Mes anterior");

        page.WaitForAssertion(() => Assert.Equal("Noviembre de 2026", page.Find(".month").TextContent));
        Assert.Equal([MonthPath("2026-12"), MonthPath("2026-11"), MonthPath("2026-12"), MonthPath("2026-11")], MonthsAsked());
    }

    [Fact]
    public void The_month_reloads_when_the_app_comes_back_to_the_front_and_with_the_refresh_button()
    {
        var page = Open();

        page.InvokeAsync(() => Services.GetRequiredService<AppFocus>().OnReturned());
        page.WaitForAssertion(() => Assert.Equal(2, MonthsAsked().Count));
        page.Find("button[aria-label='Actualizar']").Click();

        page.WaitForAssertion(() => Assert.Equal(3, MonthsAsked().Count));
        Assert.Equal(3, Api.To("api/members/names").Count());
    }

    // ---- Adding

    [Fact]
    public void A_new_entry_starts_as_the_person_signed_in_received_today_and_is_added()
    {
        Api.Answer("api/income", AnaSalary, "POST", HttpStatusCode.Created);
        var page = Open();

        page.Find(".add-income").Click();
        page.WaitForAssertion(() => Assert.Equal("Ana", Input(page, "income-earner")));
        Assert.Equal(("Salario", "13/12/2026", (string?)null), (Input(page, "income-kind"), Input(page, "income-date"), Input(page, "income-amount")));
        Assert.DoesNotContain("Escribe un número", page.Find(".mud-dialog").TextContent, StringComparison.Ordinal); // empty, not yet wrong
        Assert.True(DialogButtonElement(page, "Agregar").HasAttribute("disabled"));
        Amount(page, "4500000");
        page.WaitForAssertion(() => Assert.Contains("Se guardará: $ 4.500.000.", Spaces(page.Find(".mud-dialog .income-amount").TextContent), StringComparison.Ordinal));
        DialogButton(page, "Agregar");

        page.WaitForAssertion(() => Assert.Single(Api.To("api/income", "POST")));
        var sent = Api.Body<IncomeEntryRequest>(Api.To("api/income", "POST").Single());
        Assert.Equal(7, sent.Id!.Value.Version); // made by the app
        Assert.Equal(new IncomeEntryRequest(sent.Id, AnaId, IncomeKind.Salary, new(2026, 12, 13), 4_500_000m, null), sent);
        page.WaitForAssertion(() => Assert.Equal(2, MonthsAsked().Count)); // reloaded
        Assert.Empty(page.FindAll(".mud-dialog"));
    }

    [Fact]
    public void The_amount_shows_as_it_will_be_saved_so_a_misread_one_is_seen()
    {
        var page = Open();
        page.Find(".add-income").Click();

        Amount(page, "1.5"); // a dot separates thousands here: fifteen pesos

        page.WaitForAssertion(() => Assert.Contains("Se guardará: $ 15.", Spaces(page.Find(".mud-dialog .income-amount").TextContent), StringComparison.Ordinal));
    }

    [Fact]
    public void In_another_month_a_new_entry_starts_on_its_first_day()
    {
        var page = Open();
        Arrow(page, "Mes anterior");
        page.WaitForAssertion(() => Assert.Equal("Noviembre de 2026", page.Find(".month").TextContent));

        page.Find(".add-income").Click();

        page.WaitForAssertion(() => Assert.Equal("1/11/2026", Input(page, "income-date")));
    }

    [Fact]
    public void An_entry_for_the_household_in_another_month_is_added_and_its_month_shown()
    {
        var month = new IncomeMonthResponse(new(2027, 12, 1), 300_000m, [Entry(null, IncomeKind.Bonus, new(2027, 12, 13), 300_000m, "Rifa", AnaId)]);
        Api.Answer(MonthPath("2027-12"), month);
        Api.Answer("api/income", month.Entries[0], "POST", HttpStatusCode.Created);
        var page = Open();

        page.Find(".add-income").Click();
        Choose(page, "income-earner", "Hogar");
        Choose(page, "income-kind", "Bonificación");
        Date(page, "13/12/2027"); // a year from today: the latest allowed
        Amount(page, "300000");
        page.Find(".mud-dialog .income-note input").Change("  Rifa ");
        DialogButton(page, "Agregar");

        page.WaitForAssertion(() => Assert.Equal("Diciembre de 2027", page.Find(".month").TextContent));
        var sent = Api.Body<IncomeEntryRequest>(Api.To("api/income", "POST").Single());
        Assert.Equal((null, IncomeKind.Bonus, new DateOnly(2027, 12, 13), 300_000m, "  Rifa "), (sent.MemberId, sent.Kind, sent.ReceivedOn!.Value, sent.Amount!.Value, sent.Description));
        Assert.True(ArrowElement(page, "Mes siguiente").HasAttribute("disabled")); // no later month can hold income
        Assert.False(ArrowElement(page, "Mes anterior").HasAttribute("disabled"));
    }

    [Fact]
    public void No_month_before_January_2000_can_be_shown()
    {
        Api.Answer(MonthPath("2000-01"), new IncomeMonthResponse(new(2000, 1, 1), 0m, []));
        Api.Answer("api/income", AnaSalary, "POST", HttpStatusCode.Created);
        var page = Open();
        page.Find(".add-income").Click();
        Date(page, "1/1/2000");
        Amount(page, "100");

        DialogButton(page, "Agregar");

        page.WaitForAssertion(() => Assert.Equal("Enero de 2000", page.Find(".month").TextContent));
        Assert.True(ArrowElement(page, "Mes anterior").HasAttribute("disabled"));
    }

    [Fact]
    public void A_date_typed_with_one_digit_day_and_month_is_read()
    {
        Api.Answer("api/income", AnaSalary, "POST", HttpStatusCode.Created);
        var page = Open();
        page.Find(".add-income").Click();
        Amount(page, "100");

        Date(page, "5/1/2027");
        DialogButton(page, "Agregar");

        page.WaitForAssertion(() => Assert.Single(Api.To("api/income", "POST")));
        Assert.Equal(new DateOnly(2027, 1, 5), Api.Body<IncomeEntryRequest>(Api.To("api/income", "POST").Single()).ReceivedOn);
    }

    [Fact]
    public void While_it_saves_the_dialog_stays_open_until_the_answer()
    {
        var release = Api.Hold("api/income", "POST");
        Api.Answer("api/income", AnaSalary, "POST", HttpStatusCode.Created);
        var page = Open();
        page.Find(".add-income").Click();
        Amount(page, "4500000");

        DialogButton(page, "Agregar");
        page.WaitForAssertion(() => Assert.True(DialogButtonElement(page, "Agregar").HasAttribute("disabled")));
        page.Find(".mud-overlay-dialog").Click(); // tapped away while it saves: closing now would reload before the entry lands
        Assert.Single(page.FindAll(".mud-dialog"));
        Assert.Single(MonthsAsked());
        release.SetResult();

        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".mud-dialog")));
        page.WaitForAssertion(() => Assert.Equal(2, MonthsAsked().Count)); // after the save
    }

    [Fact]
    public void A_save_that_gets_no_answer_is_sent_again_with_the_same_id()
    {
        Api.TimesOut("api/income", "POST");
        var page = Open();
        page.Find(".add-income").Click();
        Amount(page, "4500000");

        DialogButton(page, "Agregar");
        page.WaitForAssertion(() => Assert.Contains("No se pudo agregar el ingreso. Inténtalo de nuevo.", page.Find(".mud-dialog .general-error").TextContent, StringComparison.Ordinal));
        Api.Answer("api/income", AnaSalary, "POST"); // it had been saved: the retry gets it back
        DialogButton(page, "Agregar");

        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".mud-dialog")));
        var ids = Api.To("api/income", "POST").Select(r => Api.Body<IncomeEntryRequest>(r).Id).ToList();
        Assert.Equal(2, ids.Count);
        Assert.Equal(ids[0], ids[1]);
    }

    [Fact]
    public void A_dialog_closed_after_a_save_that_got_no_answer_shows_that_saves_month()
    {
        Api.TimesOut("api/income", "POST");
        var page = Open();
        page.Find(".add-income").Click();
        Date(page, "30/11/2026");
        Amount(page, "850000");
        DialogButton(page, "Agregar");
        page.WaitForAssertion(() => page.Find(".mud-dialog .general-error"));

        page.Find(".mud-overlay-dialog").Click(); // not saving any more: tapping away closes it

        page.WaitForAssertion(() => Assert.Equal("Noviembre de 2026", page.Find(".month").TextContent)); // where it may have been saved
        Assert.Empty(page.FindAll(".mud-dialog"));
    }

    [Fact]
    public void After_two_saves_without_an_answer_the_first_ones_month_is_shown()
    {
        // The entry keeps the values of the first save that reached the server (later ones only find it there),
        // so the first unanswered save is the best guess of where it is.
        Api.TimesOut("api/income", "POST");
        var page = Open();
        page.Find(".add-income").Click();
        Date(page, "30/11/2026");
        Amount(page, "850000");
        DialogButton(page, "Agregar");
        page.WaitForAssertion(() => page.Find(".mud-dialog .general-error"));
        Date(page, "1/12/2026");
        DialogButton(page, "Agregar");
        page.WaitForAssertion(() => Assert.Equal(2, Api.To("api/income", "POST").Count()));

        DialogButton(page, "Cancelar");

        page.WaitForAssertion(() => Assert.Equal("Noviembre de 2026", page.Find(".month").TextContent));
    }

    [Fact]
    public void An_earner_deactivated_while_the_dialog_is_open_is_asked_for_again()
    {
        var page = Open();
        page.Find(".add-income").Click();
        Choose(page, "income-earner", "Luis");
        Amount(page, "3900000");
        Api.Answer("api/members/names", new List<FamilyMemberResponse> { Family[0], Family[1] with { Active = false }, Family[2] });

        page.InvokeAsync(() => Services.GetRequiredService<AppFocus>().OnReturned()); // back from another app: the page reloads
        page.WaitForAssertion(() => Assert.Equal(2, MonthsAsked().Count));
        Amount(page, "3900001"); // the dialog redraws

        page.WaitForAssertion(() => Assert.Contains("Elige quién lo recibió.", page.Find(".mud-dialog .income-earner").TextContent, StringComparison.Ordinal));
        Assert.True(DialogButtonElement(page, "Agregar").HasAttribute("disabled"));
    }

    [Fact]
    public void A_save_changed_after_one_that_failed_closes_on_the_month_it_was_saved_in()
    {
        Api.Respond("api/income", HttpStatusCode.InternalServerError, "POST");
        var page = Open();
        page.Find(".add-income").Click();
        Date(page, "30/11/2026");
        Amount(page, "850000");
        DialogButton(page, "Agregar");
        page.WaitForAssertion(() => page.Find(".mud-dialog .general-error"));
        Api.Raw("api/income", HttpStatusCode.Conflict, FakeApi.Problem("id"), "POST"); // the first had been saved
        Date(page, "1/12/2026");
        Amount(page, "860000");

        DialogButton(page, "Agregar");

        page.WaitForAssertion(() => Assert.Contains("Este ingreso ya se había guardado, sin tus últimos cambios.", page.Markup, StringComparison.Ordinal));
        page.WaitForAssertion(() => Assert.Equal("Noviembre de 2026", page.Find(".month").TextContent));
        Assert.Empty(page.FindAll(".mud-dialog"));
    }

    [Fact]
    public void An_entry_deleted_while_its_save_was_retried_closes_and_says_so()
    {
        Api.Raw("api/income", HttpStatusCode.Conflict, FakeApi.Problem(), "POST");
        var page = Open();
        page.Find(".add-income").Click();
        Amount(page, "4500000");

        DialogButton(page, "Agregar");

        page.WaitForAssertion(() => Assert.Contains("El ingreso se eliminó mientras se guardaba.", page.Markup, StringComparison.Ordinal));
        Assert.Empty(page.FindAll(".mud-dialog"));
        page.WaitForAssertion(() => Assert.Equal(2, MonthsAsked().Count));
    }

    [Fact]
    public void An_earner_deactivated_meanwhile_is_refused_and_drops_out_of_the_choices()
    {
        Api.Raw("api/income", HttpStatusCode.Conflict, FakeApi.Problem("memberId"), "POST");
        var page = Open();
        page.Find(".add-income").Click();
        Choose(page, "income-earner", "Luis");
        Amount(page, "3900000");
        Api.Answer("api/members/names", new List<FamilyMemberResponse> { Family[0], Family[1] with { Active = false }, Family[2] });

        DialogButton(page, "Agregar");

        page.WaitForAssertion(() => Assert.Contains("Esa persona ya no está activa: elige a otra o «Hogar».", page.Find(".mud-dialog .income-earner").TextContent, StringComparison.Ordinal));
        page.WaitForAssertion(() => Assert.Equal(2, MonthsAsked().Count)); // reloaded behind the dialog
        page.WaitForAssertion(() => Assert.Equal("", Input(page, "income-earner")));
        Assert.True(DialogButtonElement(page, "Agregar").HasAttribute("disabled"));
        Choose(page, "income-earner", "Hogar");
        page.WaitForAssertion(() => Assert.DoesNotContain("ya no está activa", page.Find(".mud-dialog .income-earner").TextContent, StringComparison.Ordinal));
        Assert.False(DialogButtonElement(page, "Agregar").HasAttribute("disabled"));
    }

    [Theory]
    [InlineData("amount", "income-amount")]
    [InlineData("receivedOn", "income-date")]
    [InlineData("description", "income-note")]
    public void A_value_the_server_refuses_is_shown_at_its_field(string field, string css)
    {
        var message = field switch
        {
            "amount" => IncomeLabels.AmountRule,
            "receivedOn" => RuleTexts.Date,
            _ => RuleTexts.Note,
        };
        Api.Raw("api/income", HttpStatusCode.BadRequest, FakeApi.Problem(field), "POST");
        var page = Open();
        page.Find(".add-income").Click();
        Amount(page, "4500000");

        DialogButton(page, "Agregar");

        page.WaitForAssertion(() => Assert.Contains(message, page.Find($".mud-dialog .{css}").TextContent, StringComparison.Ordinal));
        Assert.Single(MonthsAsked()); // nothing changed meanwhile
    }

    [Theory]
    [InlineData("amount", "income-amount")]
    [InlineData("receivedOn", "income-date")]
    [InlineData("description", "income-note")]
    public void A_refusal_at_a_field_goes_once_that_field_changes(string field, string css)
    {
        Api.Raw("api/income", HttpStatusCode.BadRequest, FakeApi.Problem(field), "POST");
        var page = Open();
        page.Find(".add-income").Click();
        Amount(page, "4500000");
        DialogButton(page, "Agregar");
        page.WaitForAssertion(() => Assert.NotNull(page.Find($".mud-dialog .{css}").QuerySelector(".mud-input-error")));

        switch (field)
        {
            case "amount":
                Amount(page, "4600000");
                break;
            case "receivedOn":
                Date(page, "14/12/2026");
                break;
            default:
                page.Find(".mud-dialog .income-note input").Change("Otra nota");
                break;
        }

        page.WaitForAssertion(() => Assert.Null(page.Find($".mud-dialog .{css}").QuerySelector(".mud-input-error")));
    }

    [Theory]
    [InlineData("0", IncomeLabels.AmountRule)]
    [InlineData("-5", IncomeLabels.AmountRule)]
    [InlineData("0,001", IncomeLabels.AmountRule)]
    [InlineData("abc", AmountInput.NotANumber)]
    public void An_amount_that_breaks_the_rules_cant_be_saved(string typed, string message)
    {
        var page = Open();
        page.Find(".add-income").Click();

        Amount(page, typed);

        page.WaitForAssertion(() => Assert.Contains(message, page.Find(".mud-dialog .income-amount").TextContent, StringComparison.Ordinal));
        Assert.True(DialogButtonElement(page, "Agregar").HasAttribute("disabled"));
    }

    [Fact]
    public void An_amount_cleared_after_one_that_cant_be_read_isnt_called_wrong()
    {
        var page = Open();
        page.Find(".add-income").Click();
        Amount(page, "abc");
        page.WaitForAssertion(() => Assert.NotNull(page.Find(".mud-dialog .income-amount").QuerySelector(".mud-input-error")));

        Amount(page, ""); // empty: not wrong, the same in every amount field (AmountInput)

        page.WaitForAssertion(() => Assert.Null(page.Find(".mud-dialog .income-amount").QuerySelector(".mud-input-error")));
        Assert.True(DialogButtonElement(page, "Agregar").HasAttribute("disabled"));
    }

    [Theory]
    [InlineData("", "Elige la fecha.")]
    [InlineData("abc", "Escribe la fecha como dd/mm/aaaa.")]
    [InlineData("31/02/2026", "Escribe la fecha como dd/mm/aaaa.")]
    [InlineData("14/12/2027", null)]   // more than a year ahead (a typo)
    [InlineData("31/12/1999", null)]
    public void A_date_that_cant_be_read_or_is_outside_the_window_cant_be_saved(string typed, string? message)
    {
        var page = Open();
        page.Find(".add-income").Click();
        Amount(page, "100");

        Date(page, typed);

        page.WaitForAssertion(() => Assert.Contains(message ?? RuleTexts.Date, page.Find(".mud-dialog .income-date").TextContent, StringComparison.Ordinal));
        Assert.True(DialogButtonElement(page, "Agregar").HasAttribute("disabled"));
    }

    [Fact]
    public void Cancelling_sends_nothing_and_reloads()
    {
        var page = Open();
        page.Find(".add-income").Click();

        DialogButton(page, "Cancelar");

        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".mud-dialog")));
        Assert.Empty(Api.To("api/income", "POST"));
        page.WaitForAssertion(() => Assert.Equal(2, MonthsAsked().Count));
    }

    // ---- Editing

    [Fact]
    public void Editing_shows_the_entry_and_who_recorded_it_and_saves_every_value()
    {
        Api.Respond($"api/income/{Interest.Id}", HttpStatusCode.NoContent, "PUT");
        var page = Open();

        Action(page, "Otro · Hogar · 31 dic", "Editar");
        page.WaitForAssertion(() => Assert.Equal(("Hogar", "Otro", "31/12/2026"), (Input(page, "income-earner"), Input(page, "income-kind"), Input(page, "income-date"))));
        Assert.Equal(("120000,5", "Intereses"), (Input(page, "income-amount"), Input(page, "income-note")));
        Assert.Equal("Lo registró Luis.", page.Find(".mud-dialog .recorded-by").TextContent);
        Choose(page, "income-earner", "Luis");
        Amount(page, "125000");
        DialogButton(page, "Guardar");

        page.WaitForAssertion(() => Assert.Single(Api.To($"api/income/{Interest.Id}", "PUT")));
        Assert.Equal(new IncomeEntryRequest(null, LuisId, IncomeKind.Other, new(2026, 12, 31), 125_000m, "Intereses"), Api.Body<IncomeEntryRequest>(Api.To($"api/income/{Interest.Id}", "PUT").Single()));
        page.WaitForAssertion(() => Assert.Equal(2, MonthsAsked().Count));
    }

    [Fact]
    public void An_entry_moved_to_another_month_is_shown_there()
    {
        Api.Respond($"api/income/{AnaSalary.Id}", HttpStatusCode.NoContent, "PUT");
        var page = Open();

        Action(page, "Salario · Ana · 15 dic", "Editar");
        Date(page, "30/11/2026");
        DialogButton(page, "Guardar");

        page.WaitForAssertion(() => Assert.Equal("Noviembre de 2026", page.Find(".month").TextContent));
    }

    [Fact]
    public void An_entry_may_keep_naming_a_member_deactivated_since()
    {
        var page = Open();
        Arrow(page, "Mes anterior");
        page.WaitForAssertion(() => Assert.Equal("Noviembre de 2026", page.Find(".month").TextContent));

        Action(page, "Bonificación · Marta · 30 nov", "Editar");
        page.WaitForAssertion(() => Assert.Equal("Marta (desactivado)", Input(page, "income-earner")));
        page.Find(".mud-dialog .income-earner").MouseDown();

        page.WaitForAssertion(() => Assert.Equal(["Ana", "Luis", "Marta (desactivado)", "Hogar"], page.FindAll(".mud-list-item").Select(i => i.TextContent.Trim())));
    }

    [Fact]
    public void A_new_entry_names_only_active_members_or_the_household()
    {
        var page = Open();
        page.Find(".add-income").Click();

        page.WaitForAssertion(() => page.Find(".mud-dialog .income-earner").MouseDown());

        page.WaitForAssertion(() => Assert.Equal(["Ana", "Luis", "Hogar"], page.FindAll(".mud-list-item").Select(i => i.TextContent.Trim())));
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, Refusal.Gone)]
    [InlineData(HttpStatusCode.Forbidden, "No puedes cambiar los ingresos.")]
    public void A_save_refused_because_the_entry_is_gone_or_not_allowed_closes_and_says_so(HttpStatusCode status, string message)
    {
        Api.Respond($"api/income/{AnaSalary.Id}", status, "PUT");
        var page = Open();

        Action(page, "Salario · Ana · 15 dic", "Editar");
        DialogButton(page, "Guardar");

        page.WaitForAssertion(() => Assert.Contains(message, page.Markup, StringComparison.Ordinal));
        Assert.Empty(page.FindAll(".mud-dialog"));
        page.WaitForAssertion(() => Assert.Equal(2, MonthsAsked().Count));
    }

    // ---- Deleting

    [Fact]
    public void A_delete_names_the_exact_amount_with_its_centavos()
    {
        var page = Open();

        Action(page, "Otro · Hogar · 31 dic", "Eliminar");

        page.WaitForAssertion(() => Assert.Contains("$ 120.000,50. Se elimina para siempre.", Spaces(page.Find(".mud-dialog").TextContent), StringComparison.Ordinal));
    }

    [Fact]
    public void Deleting_is_confirmed_first()
    {
        Api.Respond($"api/income/{AnaSalary.Id}", HttpStatusCode.NoContent, "DELETE");
        var page = Open();

        Action(page, "Salario · Ana · 15 dic", "Eliminar");
        page.WaitForAssertion(() => Assert.Contains("Salario · Ana · 15 dic, $ 4.500.000. Se elimina para siempre.", Spaces(page.Find(".mud-dialog").TextContent), StringComparison.Ordinal));
        DialogButton(page, "Cancelar");
        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".mud-dialog")));
        Assert.Empty(Api.To($"api/income/{AnaSalary.Id}", "DELETE"));
        Action(page, "Salario · Ana · 15 dic", "Eliminar");
        DialogButton(page, "Eliminar");

        page.WaitForAssertion(() => Assert.Single(Api.To($"api/income/{AnaSalary.Id}", "DELETE")));
        page.WaitForAssertion(() => Assert.Equal(2, MonthsAsked().Count));
    }

    [Fact]
    public void An_entry_already_gone_counts_as_deleted()
    {
        Api.Respond($"api/income/{AnaSalary.Id}", HttpStatusCode.NotFound, "DELETE"); // a retry after no answer, or someone else deleted it
        var page = Open();

        Action(page, "Salario · Ana · 15 dic", "Eliminar");
        DialogButton(page, "Eliminar");

        page.WaitForAssertion(() => Assert.Equal(2, MonthsAsked().Count));
        Assert.DoesNotContain(Refusal.Gone, page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void A_delete_that_fails_says_to_try_again()
    {
        Api.Respond($"api/income/{AnaSalary.Id}", HttpStatusCode.InternalServerError, "DELETE");
        var page = Open();

        Action(page, "Salario · Ana · 15 dic", "Eliminar");
        DialogButton(page, "Eliminar");

        page.WaitForAssertion(() => Assert.Contains("No se pudo eliminar el ingreso. Inténtalo de nuevo.", page.Markup, StringComparison.Ordinal));
    }

    [Fact]
    public void Every_kind_reads_in_Spanish_and_a_new_one_fails_loudly()
    {
        Assert.Equal(["Salario", "Bonificación", "Otro"], Enum.GetValues<IncomeKind>().Select(IncomeLabels.Kind));
        Assert.Throws<ArgumentOutOfRangeException>(() => IncomeLabels.Kind((IncomeKind)99));
    }

    // ---- Helpers

    private static IncomeEntryResponse Entry(Guid? earner, IncomeKind kind, DateOnly received, decimal amount, string? note, Guid recordedBy) =>
        new(Guid.CreateVersion7(), earner, kind, received, amount, note, recordedBy, Now);

    private static string MonthPath(string month) => $"api/income?month={month}";

    /// <summary>The months loaded, in order.</summary>
    private List<string> MonthsAsked() =>
        [.. Api.To("api/income").Select(r => r.RequestUri!.PathAndQuery.TrimStart('/'))];


    [Fact]
    public void An_address_with_a_month_opens_on_it() // MonthScreen (#91): the rest of the address rules are in MonthScreenTests
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("/income?mes=2026-11");

        var page = Render<Routes>();

        page.WaitForAssertion(() => Assert.Equal("Noviembre de 2026", page.Find(".month").TextContent));
    }

    private IRenderedComponent<Routes> Navigate()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("/income");
        return Render<Routes>();
    }

    private IRenderedComponent<Routes> Open()
    {
        var page = Navigate();
        page.WaitForAssertion(() => Assert.NotNull(page.Find(".month")));
        return page;
    }

    private static AngleSharp.Dom.IElement ArrowElement(IRenderedComponent<Routes> page, string label) => page.Find($"button[aria-label='{label}']");

    private static void Arrow(IRenderedComponent<Routes> page, string label) => ArrowElement(page, label).Click();

    private static void Action(IRenderedComponent<Routes> page, string entry, string action) => MenuAction(page, $"Acciones: {entry}", action);

    private static string? Input(IRenderedComponent<Routes> page, string css) => page.Find($".mud-dialog .{css} input").GetAttribute("value");

    private static void Amount(IRenderedComponent<Routes> page, string typed)
    {
        page.WaitForAssertion(() => page.Find(".mud-dialog .income-amount input"));
        page.Find(".mud-dialog .income-amount input").Input(typed);
    }

    private static void Date(IRenderedComponent<Routes> page, string typed)
    {
        page.WaitForAssertion(() => page.Find(".mud-dialog .income-date input"));
        page.Find(".mud-dialog .income-date input").Change(typed);
    }
}
