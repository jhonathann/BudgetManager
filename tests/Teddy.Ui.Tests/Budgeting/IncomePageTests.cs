using System.Net;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Teddy.Contracts.Auth;
using Teddy.Contracts.Budgeting;
using Teddy.Domain.Budgeting;
using Teddy.Ui.Budgeting;
using Teddy.Ui.Shell;

namespace Teddy.Ui.Tests.Budgeting;

/// <summary>The income screen (#22, redesigned in #91). Today is 13 December 2026 (UTC). Names and amounts are made up (D12).</summary>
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
    public void Everyone_sees_this_months_income_by_day_the_newest_first_with_its_total()
    {
        var page = Open();

        Assert.Equal("Diciembre de 2026", page.Find(".month").TextContent);
        Assert.Equal("$ 8.520.001", Spaces(page.Find(".total").TextContent));
        Assert.Equal("3 ingresos", page.Find(".income-count").TextContent);
        Assert.Equal(["Jueves 31 de diciembre", "Martes 15 de diciembre", "Martes 1 de diciembre"], page.FindAll(".day-heading").Select(e => e.TextContent));
        Assert.Equal(["Otro", "Salario", "Salario"], page.FindAll(".income-entry-kind").Select(e => e.TextContent)); // the kind, with who received it under it
        Assert.Equal(["Hogar", "Ana", "Luis"], page.FindAll(".income-entry-who").Select(e => e.TextContent));
        Assert.Equal(["+ $ 120.001", "+ $ 4.500.000", "+ $ 3.900.000"], page.FindAll(".income-entry-amount").Select(e => Spaces(e.TextContent)));
        Assert.Equal(["Intereses"], page.FindAll(".income-entry-note").Select(e => e.TextContent));
        Assert.Contains(page.FindAll("nav a, .mud-nav-link"), a => a.TextContent.Trim() == "Ingresos"); // in everyone's menu
    }

    [Fact]
    public void Each_person_s_share_shows_in_their_colour_the_household_last()
    {
        var page = Open();

        Assert.Equal(["Ana · 53 % $ 4.500.000", "Luis · 46 % $ 3.900.000", "Hogar · 1 % $ 120.001"], page.FindAll(".income-person").Select(p => Clean(p.TextContent)));
        Assert.Equal(["--swatch: light-dark(#1E772C, #5BD46A)", "--swatch: light-dark(#6D3FE0, #B69CFF)", "--swatch: light-dark(#5C6E5E, #819683)"], page.FindAll(".income-person-dot").Select(d => d.GetAttribute("style")));
        Assert.Equal(
            ["--swatch: light-dark(#1E772C, #5BD46A); flex-grow: 52.817", "--swatch: light-dark(#6D3FE0, #B69CFF); flex-grow: 45.775", "--swatch: light-dark(#5C6E5E, #819683); flex-grow: 1.408"],
            page.FindAll(".income-shares .composition-segment").Select(s => s.GetAttribute("style")));
        Assert.Equal("Ana: 53 %", Spaces(page.FindAll(".income-shares .composition-segment")[0].GetAttribute("title")!)); // on hover
        Assert.Equal(["--swatch: light-dark(#5C6E5E, #819683)", "--swatch: light-dark(#1E772C, #5BD46A)", "--swatch: light-dark(#6D3FE0, #B69CFF)"], page.FindAll(".income-entry .row-tile").Select(t => t.GetAttribute("style")));
        Assert.Equal(["H", "A", "L"], page.FindAll(".income-entry .row-tile").Select(t => t.TextContent));
    }

    [Fact]
    public void Someone_not_read_yet_shows_as_unknown_in_the_plain_colour_after_the_family_before_the_household()
    {
        Api.Answer(MonthPath("2026-12"), new IncomeMonthResponse(new(2026, 12, 1), 300_000m,
            [Entry(null, IncomeKind.Other, new(2026, 12, 2), 100_000m, null, AnaId), Entry(Guid.CreateVersion7(), IncomeKind.Salary, new(2026, 12, 3), 100_000m, null, AnaId),
             Entry(AnaId, IncomeKind.Salary, new(2026, 12, 4), 100_000m, null, AnaId)]));

        var page = Open();

        Assert.Equal(["Ana · 34 % $ 100.000", "— · 33 % $ 100.000", "Hogar · 33 % $ 100.000"], page.FindAll(".income-person").Select(p => Clean(p.TextContent)));
        Assert.Equal(["--swatch: light-dark(#1E772C, #5BD46A)", null, "--swatch: light-dark(#5C6E5E, #819683)"], page.FindAll(".income-entry .row-tile").Select(t => t.GetAttribute("style")));
        Assert.Equal("flex-grow: 33.333", page.FindAll(".income-shares .composition-segment")[1].GetAttribute("style")); // the bar's plain colour
    }

    [Fact]
    public void A_month_without_income_says_how_to_add_some()
    {
        Api.Answer(MonthPath("2026-12"), new IncomeMonthResponse(new(2026, 12, 1), 0m, []));

        var page = Open();

        Assert.Equal("No hay ingresos en este mes. Agrega uno con «Nuevo ingreso».", page.Find(".empty").TextContent.Trim());
        Assert.Empty(page.FindAll(".income-hero"));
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

        page.WaitForAssertion(() => Assert.Equal(3, page.FindAll(".income-entry").Count));
    }

    [Fact]
    public void The_arrows_move_between_months()
    {
        var page = Open();

        Arrow(page, "Mes anterior");
        page.WaitForAssertion(() => Assert.Equal("Noviembre de 2026", page.Find(".month").TextContent));
        Assert.Equal(["Marta"], page.FindAll(".income-entry-who").Select(e => e.TextContent)); // a member deactivated since keeps their income
        Assert.Equal("1 ingreso", page.Find(".income-count").TextContent);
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
        ClickNow(page, "button[aria-label='Mes anterior']"); // (its landing may be redrawing the arrows)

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
    public void A_new_entry_starts_as_the_person_signed_in_received_on_the_first_and_is_added()
    {
        Api.Answer("api/income", AnaSalary, "POST", HttpStatusCode.Created);
        var page = Open();

        page.Find(".add-income").Click();
        page.WaitForAssertion(() => Assert.Equal("Ana", Earner(page)));
        Assert.Equal(("Salario", "Martes 01/12/2026", ""), (Kind(page), Day(page), Input(page, "income-amount")));
        Assert.Equal("true", DayChip(page, "1 del mes").GetAttribute("aria-pressed")); // «1 del mes»: income counts from the start of its month
        Assert.Empty(page.FindAll(".mud-dialog .income-date")); // no date field until «Otra fecha»
        Assert.True(DialogButtonElement(page, "Agregar").HasAttribute("disabled")); // until there is an amount
        Amount(page, "4500000");
        page.WaitForAssertion(() => Assert.Equal("4.500.000", Input(page, "income-amount"))); // typed tidy
        Assert.Contains("Se guardará: $ 4.500.000.", Spaces(page.Find(".mud-dialog .income-amount").TextContent), StringComparison.Ordinal);
        DialogButton(page, "Agregar");

        page.WaitForAssertion(() => Assert.Single(Api.To("api/income", "POST")));
        var sent = Api.Body<IncomeEntryRequest>(Api.To("api/income", "POST").Single());
        Assert.Equal(7, sent.Id!.Value.Version); // made by the app
        Assert.Equal(new IncomeEntryRequest(sent.Id, AnaId, IncomeKind.Salary, new(2026, 12, 1), 4_500_000m, null), sent);
        page.WaitForAssertion(() => Assert.Equal(2, MonthsAsked().Count)); // reloaded
        Assert.Empty(page.FindAll(".mud-dialog"));
    }

    [Fact]
    public void Hoy_picks_today_and_each_receiver_shows_in_their_colour()
    {
        Api.Answer("api/income", AnaSalary, "POST", HttpStatusCode.Created);
        var page = Open();
        page.Find(".add-income").Click();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll(".mud-dialog .income-receiver")));
        Assert.Equal(["--swatch: light-dark(#1E772C, #5BD46A)", "--swatch: light-dark(#6D3FE0, #B69CFF)", "--swatch: light-dark(#5C6E5E, #819683)"], page.FindAll(".mud-dialog .income-receiver .row-tile").Select(t => t.GetAttribute("style")));

        DayChip(page, "Hoy").Click();
        Amount(page, "100");

        page.WaitForAssertion(() => Assert.Equal("Domingo 13/12/2026", Day(page)));
        DialogButton(page, "Agregar");
        page.WaitForAssertion(() => Assert.Equal(new DateOnly(2026, 12, 13), Api.Body<IncomeEntryRequest>(Api.To("api/income", "POST").Single()).ReceivedOn));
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
    public void On_the_1st_only_1_del_mes_shows_picked_though_hoy_is_the_same_day()
    {
        Clock.SetUtcNow(new DateTimeOffset(2027, 1, 1, 12, 0, 0, TimeSpan.Zero));
        Api.Answer(MonthPath("2027-01"), new IncomeMonthResponse(new(2027, 1, 1), 0m, []));
        var page = Open();

        page.Find(".add-income").Click();

        page.WaitForAssertion(() => Assert.Equal(["true", "false", "false"], page.FindAll(".mud-dialog .income-day .chip").Select(c => c.GetAttribute("aria-pressed"))));
    }

    [Fact]
    public void In_another_month_a_new_entry_starts_on_its_first_day()
    {
        var page = Open();
        Arrow(page, "Mes anterior");
        page.WaitForAssertion(() => Assert.Equal("Noviembre de 2026", page.Find(".month").TextContent));

        page.Find(".add-income").Click();

        page.WaitForAssertion(() => Assert.Equal("Domingo 01/11/2026", Day(page)));
        Assert.Equal("true", DayChip(page, "1 del mes").GetAttribute("aria-pressed"));
    }

    [Fact]
    public void An_entry_for_the_household_in_another_month_is_added_and_its_month_shown()
    {
        var month = new IncomeMonthResponse(new(2027, 12, 1), 300_000m, [Entry(null, IncomeKind.Bonus, new(2027, 12, 13), 300_000m, "Rifa", AnaId)]);
        Api.Answer(MonthPath("2027-12"), month);
        Api.Answer("api/income", month.Entries[0], "POST", HttpStatusCode.Created);
        var page = Open();

        page.Find(".add-income").Click();
        PickEarner(page, "Hogar");
        PickKind(page, "Bonificación");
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
        PickEarner(page, "Luis");
        Amount(page, "3900000");
        Api.Answer("api/members/names", new List<FamilyMemberResponse> { Family[0], Family[1] with { Active = false }, Family[2] });

        page.InvokeAsync(() => Services.GetRequiredService<AppFocus>().OnReturned()); // back from another app: the page reloads
        page.WaitForAssertion(() => Assert.Equal(2, MonthsAsked().Count));
        Amount(page, "3900001"); // the dialog redraws

        page.WaitForAssertion(() => Assert.Contains("Elige quién lo recibió.", page.Find(".mud-dialog .income-earner").TextContent, StringComparison.Ordinal));
        Assert.True(DialogButtonElement(page, "Agregar").HasAttribute("disabled"));
        Assert.Equal("income-earner-error", page.Find(".mud-dialog fieldset.income-earner").GetAttribute("aria-describedby")); // read out with the choices
        Assert.Equal("alert", page.Find("#income-earner-error").GetAttribute("role")); // and said when it shows
        Assert.All(page.FindAll(".mud-dialog .income-receiver input"), i => Assert.Equal("true", i.GetAttribute("aria-invalid")));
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
        PickEarner(page, "Luis");
        Amount(page, "3900000");
        Api.Answer("api/members/names", new List<FamilyMemberResponse> { Family[0], Family[1] with { Active = false }, Family[2] });

        DialogButton(page, "Agregar");

        page.WaitForAssertion(() => Assert.Contains("Esa persona ya no está activa: elige a otra o «Hogar».", page.Find(".mud-dialog .income-earner").TextContent, StringComparison.Ordinal));
        page.WaitForAssertion(() => Assert.Equal(2, MonthsAsked().Count)); // reloaded behind the dialog
        page.WaitForAssertion(() => Assert.Equal("", Earner(page))); // none chosen
        Assert.True(DialogButtonElement(page, "Agregar").HasAttribute("disabled"));
        PickEarner(page, "Hogar");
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
    [InlineData("0")]
    [InlineData("0,001")] // two decimals at most: 0,00
    public void An_amount_that_breaks_the_rules_cant_be_saved(string typed)
    {
        var page = Open();
        page.Find(".add-income").Click();

        Amount(page, typed);

        page.WaitForAssertion(() => Assert.Contains(IncomeLabels.AmountRule, page.Find(".mud-dialog .income-amount").TextContent, StringComparison.Ordinal));
        Assert.True(DialogButtonElement(page, "Agregar").HasAttribute("disabled"));
    }

    [Fact]
    public void Letters_and_signs_typed_in_the_amount_are_dropped()
    {
        var page = Open();
        page.Find(".add-income").Click();

        Amount(page, "-5a0");

        page.WaitForAssertion(() => Assert.Equal("50", Input(page, "income-amount")));
        Assert.Null(page.Find(".mud-dialog .income-amount").QuerySelector(".mud-input-error"));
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
        page.WaitForAssertion(() => Assert.Equal(("Hogar", "Otro", "Jueves 31/12/2026"), (Earner(page), Kind(page), Day(page))));
        Assert.Equal(("31/12/2026", "120.000,5", "Intereses"), (Input(page, "income-date"), Input(page, "income-amount"), Input(page, "income-note"))); // neither the 1st nor today: «Otra fecha»
        Assert.Equal("Lo registró Luis.", page.Find(".mud-dialog .recorded-by").TextContent);
        PickEarner(page, "Luis");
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

        page.WaitForAssertion(() => Assert.Equal("Marta (desactivado)", Earner(page)));
        Assert.Equal(["Ana", "Luis", "Marta (desactivado)", "Hogar"], Earners(page));
    }

    [Fact]
    public void A_new_entry_names_only_active_members_or_the_household()
    {
        var page = Open();
        page.Find(".add-income").Click();

        page.WaitForAssertion(() => Assert.Equal(["Ana", "Luis", "Hogar"], Earners(page)));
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
    public void A_delete_asks_nothing_names_the_exact_amount_and_is_sent_once_deshacer_has_gone()
    {
        Api.Respond($"api/income/{Interest.Id}", HttpStatusCode.NoContent, "DELETE");
        var page = Open();

        Action(page, "Otro · Hogar · 31 dic", "Eliminar");

        page.WaitForAssertion(() => Assert.Equal(2, page.FindAll(".income-entry").Count)); // gone from the list at once
        Assert.Empty(page.FindAll(".mud-dialog")); // no question
        Assert.Contains("Ingreso eliminado: Otro · Hogar · 31 dic, $ 120.000,50.", Spaces(page.Markup), StringComparison.Ordinal);
        Assert.Equal("$ 8.400.000", Spaces(page.Find(".total").TextContent)); // the total is of what shows
        Clock.Advance(PendingDeletes.UndoTime - TimeSpan.FromSeconds(0.1));
        Assert.Empty(Api.To($"api/income/{Interest.Id}", "DELETE")); // not yet
        Clock.Advance(TimeSpan.FromSeconds(0.1));
        page.WaitForAssertion(() => Assert.Single(Api.To($"api/income/{Interest.Id}", "DELETE")));
        page.WaitForAssertion(() => Assert.Equal(2, MonthsAsked().Count));
    }

    [Fact]
    public async Task Deshacer_keeps_the_entry_and_sends_nothing()
    {
        var page = Open();
        Action(page, "Salario · Ana · 15 dic", "Eliminar");
        page.WaitForAssertion(() => Assert.Equal(2, page.FindAll(".income-entry").Count));

        page.WaitForAssertion(() => page.FindAll("button").Single(b => b.TextContent.Trim() == "Deshacer").Click());

        page.WaitForAssertion(() => Assert.Equal(3, page.FindAll(".income-entry").Count)); // back
        Clock.Advance(TimeSpan.FromSeconds(10));
        await page.InvokeAsync(() => { }); // what the clock let run, has run
        Assert.Empty(Api.To($"api/income/{AnaSalary.Id}", "DELETE"));
    }

    [Fact]
    public async Task Leaving_the_screen_before_deshacer_has_gone_keeps_the_entry()
    {
        var page = Open();
        Action(page, "Salario · Ana · 15 dic", "Eliminar");
        page.WaitForAssertion(() => Assert.Equal(2, page.FindAll(".income-entry").Count));

        Services.GetRequiredService<NavigationManager>().NavigateTo("/");
        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".add-income")));
        Clock.Advance(TimeSpan.FromSeconds(10));
        await page.InvokeAsync(() => { }); // what the clock let run, has run

        Assert.Empty(Api.To($"api/income/{AnaSalary.Id}", "DELETE"));
    }

    [Fact]
    public void An_entry_already_gone_counts_as_deleted()
    {
        Api.Respond($"api/income/{AnaSalary.Id}", HttpStatusCode.NotFound, "DELETE"); // a retry after no answer, or someone else deleted it
        var page = Open();

        Action(page, "Salario · Ana · 15 dic", "Eliminar");
        Clock.Advance(PendingDeletes.UndoTime);

        page.WaitForAssertion(() => Assert.Equal(2, MonthsAsked().Count));
        Assert.DoesNotContain(Refusal.Gone, page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void A_delete_that_fails_says_to_try_again_and_the_entry_comes_back()
    {
        Api.Respond($"api/income/{AnaSalary.Id}", HttpStatusCode.InternalServerError, "DELETE");
        var page = Open();

        Action(page, "Salario · Ana · 15 dic", "Eliminar");
        Clock.Advance(PendingDeletes.UndoTime);

        page.WaitForAssertion(() => Assert.Contains("No se pudo eliminar el ingreso. Inténtalo de nuevo.", page.Markup, StringComparison.Ordinal));
        page.WaitForAssertion(() => Assert.Equal(3, page.FindAll(".income-entry").Count));
    }

    [Fact]
    public void Only_a_member_s_or_the_household_s_colour_reaches_the_screen()
    {
        Assert.Equal("--swatch: light-dark(#C2185B, #FF7FA8)", PersonColors.Swatch("#FF7FA8"));
        Assert.Equal("--swatch: light-dark(#5C6E5E, #819683)", PersonColors.Swatch(Teddy.Domain.Members.MemberColors.Household));
        Assert.Null(PersonColors.Swatch("#8FA3B8")); // a category's, not a person's: the plain tile
        Assert.Null(PersonColors.Swatch(null));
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

    /// <summary>Who the form says received it ("" for none).</summary>
    private static string Earner(IRenderedComponent<Routes> page) =>
        page.FindAll(".mud-dialog .income-receiver.chosen .income-receiver-name").Select(n => n.TextContent).SingleOrDefault("");

    /// <summary>Who the form offers, in order.</summary>
    private static List<string> Earners(IRenderedComponent<Routes> page) =>
        [.. page.FindAll(".mud-dialog .income-receiver-name").Select(n => n.TextContent)];

    private static void PickEarner(IRenderedComponent<Routes> page, string name)
    {
        page.WaitForAssertion(() => Assert.Contains(name, Earners(page)));
        page.FindAll(".mud-dialog .income-receiver").Single(r => r.QuerySelector(".income-receiver-name")!.TextContent == name).QuerySelector("input")!.Change("on");
    }

    private static string Kind(IRenderedComponent<Routes> page) =>
        page.FindAll(".mud-dialog .income-kind .mud-radio").Single(r => ((AngleSharp.Html.Dom.IHtmlInputElement)r.QuerySelector("input")!).IsChecked).TextContent.Trim();

    private static void PickKind(IRenderedComponent<Routes> page, string label) =>
        page.FindAll(".mud-dialog .income-kind .mud-radio").Single(r => r.TextContent.Trim() == label).QuerySelector("input")!.Click();

    /// <summary>The day the form shows beside its chips.</summary>
    private static string Day(IRenderedComponent<Routes> page) => page.Find(".mud-dialog .day-choice-shown").TextContent;

    private static AngleSharp.Dom.IElement DayChip(IRenderedComponent<Routes> page, string label) =>
        page.FindAll(".mud-dialog .income-day .chip").Single(c => c.TextContent == label);

    private static void Amount(IRenderedComponent<Routes> page, string typed)
    {
        page.WaitForAssertion(() => page.Find(".mud-dialog .income-amount input"));
        page.Find(".mud-dialog .income-amount input").Input(typed);
    }

    // Types a date in the date field, which «Otra fecha» opens.
    private static void Date(IRenderedComponent<Routes> page, string typed)
    {
        page.WaitForAssertion(() => page.Find(".mud-dialog .income-day"));
        if (page.FindAll(".mud-dialog .income-date input").Count == 0)
        {
            DayChip(page, "Otra fecha").Click();
        }

        page.WaitForAssertion(() => page.Find(".mud-dialog .income-date input"));
        page.Find(".mud-dialog .income-date input").Input(typed); // read as it is typed (#162)
    }
}
