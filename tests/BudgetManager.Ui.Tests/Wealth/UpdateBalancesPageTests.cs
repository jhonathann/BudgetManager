using System.Net;
using BudgetManager.Contracts.Budgeting;
using BudgetManager.Contracts.Wealth;
using BudgetManager.Domain.Accounts;
using BudgetManager.Domain.Categories;
using BudgetManager.Ui.Shell;
using BudgetManager.Ui.Wealth;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace BudgetManager.Ui.Tests.Wealth;

/// <summary>«Actualizar saldos» (D35, #181). Today is 13 December 2026 (UTC). Names and amounts are made up (D12).</summary>
public class UpdateBalancesPageTests : UiTestContext
{
    private static readonly ReturnsResponse Returns = new(1_000_000m, 1_100_000m, 100_000m, 0.1m, null, null);

    private static readonly AccountResponse Bank = Account("Cuenta de ahorros", AccountKind.Bank, 9_200_000m);
    private static readonly AccountResponse Fund = Account("Conservador", AccountKind.Investment, 1_100_000m) with { FollowsReturn = true, Returns = Returns };
    private static readonly AccountResponse Loan = Account("Crédito del carro", AccountKind.Debt, 10_000_000m);
    private static readonly AccountResponse Fresh = Account("CDT", AccountKind.Investment, 0m) with { LatestOn = null };
    private static readonly AccountResponse Old = Account("Vieja", AccountKind.Bank, 0m) with { Archived = true };

    private static AccountResponse Account(string name, AccountKind kind, decimal value) =>
        new(Guid.CreateVersion7(), name, kind, null, null, false, null, false, new DateOnly(2026, 11, 15), value, null, value);

    private static WealthResponse Wealth(params AccountResponse[] accounts) => new(0m, accounts, Returns, [], [], []);

    public UpdateBalancesPageTests()
    {
        Api.Answer("api/wealth", Wealth(Bank, Fund, Loan, Fresh, Old));
        Api.Answer("api/wealth/logged-contributions?month=2026-12", new List<LoggedContributionResponse>());
        Api.Answer("api/wealth/entries", new List<AccountDayRecordResponse>()); // no records on the day chosen, whatever it is
        Api.Answer("api/wealth/logged-contributions?month=2026-11", new List<LoggedContributionResponse> { new(Fund.Id, 700_000m) });
        Api.Answer("api/overview/2026-12", Budget(12));
        Api.Answer("api/overview/2026-11", Budget(11));
    }

    private static MonthOverviewResponse Budget(int month, params (CategoryKind Kind, decimal Available)[] categories) =>
        new(new DateOnly(2026, month, 1), new DateOnly(2026, 1, 1), 10_000_000m,
            [.. categories.Select(c => new CategoryOverviewResponse(Guid.CreateVersion7(), "Categoría", false, 0.1m, c.Available, 0m, c.Available, 200_000m, c.Available - 200_000m, [], "#336699", c.Kind))]);

    // ---- What it shows

    [Fact]
    public void Every_active_account_shows_by_class_with_its_latest_value()
    {
        var page = Open();

        Assert.Equal(["Disponible", "Inversiones", "Deudas"], page.FindAll(".balances-class h2").Select(h => h.TextContent));
        Assert.Equal(
            ["Cuenta de ahorros Último: $ 9.200.000 · 15/11/2026", "Conservador Último: $ 1.100.000 · 15/11/2026", "CDT Aún sin registros", "Crédito del carro Último: $ 10.000.000 · 15/11/2026"],
            page.FindAll(".balances-account").Select(a => Clean(string.Join(" ", a.Children.Select(c => c.TextContent)))));
        Assert.Equal(["Valor hoy", "Valor hoy", "Valor hoy", "Lo que se debe hoy"], page.FindAll(".balances-value label").Select(l => Clean(l.TextContent)));
        Assert.Single(page.FindAll(".balances-contribution")); // only the followed one
        Assert.Equal("Guardar", Clean(SaveButton(page).TextContent));
        Assert.True(SaveButton(page).HasAttribute("disabled")); // nothing typed yet
        Assert.Equal("wealth", page.Find(".account-back").GetAttribute("href"));
    }

    [Fact]
    public void It_starts_on_the_family_s_today_and_offers_last_month_s_end()
    {
        Clock.SetUtcNow(new DateTimeOffset(2026, 12, 14, 3, 0, 0, TimeSpan.Zero)); // still 13 December in Bogotá
        var page = Open();

        Assert.Contains("Domingo 13/12/2026", page.Find(".day-choice-shown").TextContent, StringComparison.Ordinal);
        page.FindAll(".balances-day .chip").Single(c => c.TextContent == "Fin del mes pasado").Click();

        page.WaitForAssertion(() => Assert.Contains("Lunes 30/11/2026", page.Find(".day-choice-shown").TextContent, StringComparison.Ordinal));
    }

    [Fact]
    public void With_no_active_account_it_says_so()
    {
        Api.Answer("api/wealth", Wealth(Old));

        var page = Open();

        Assert.Equal("Aún no hay cuentas activas.", Clean(page.Find(".empty").TextContent));
        Assert.Empty(page.FindAll(".balances-save"));
    }

    [Fact]
    public void Accounts_that_can_t_be_loaded_offer_to_retry()
    {
        Api.Respond("api/wealth", HttpStatusCode.InternalServerError);
        Services.GetRequiredService<NavigationManager>().NavigateTo("/wealth/update");

        var page = Render<Routes>();

        page.WaitForAssertion(() => Assert.Contains("No se pudieron cargar las cuentas.", page.Markup, StringComparison.Ordinal));
        Api.Answer("api/wealth", Wealth(Bank));
        page.FindAll("button").Single(b => b.TextContent.Trim() == "Reintentar").Click();
        page.WaitForAssertion(() => Assert.Single(page.FindAll(".balances-row")));
    }

    [Fact]
    public void Patrimonio_opens_it_for_any_member()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("/wealth");
        var page = Render<Routes>();

        page.WaitForAssertion(() => Assert.Equal("wealth/update", page.Find(".wealth-update-balances").GetAttribute("href")));
    }

    // ---- Saving

    [Fact]
    public void Only_the_accounts_typed_in_are_saved_each_value_before_worked_out()
    {
        Api.Respond("api/wealth/entries", HttpStatusCode.NoContent, "PUT");
        var page = Open();

        Value(page, Bank, "9500000");
        Value(page, Fund, "1900000");
        Contribution(page, "700000");
        page.WaitForAssertion(() => Assert.Contains("Antes del aporte: $ 1.200.000", Spaces(page.Find(".balances-contribution").TextContent), StringComparison.Ordinal));
        Assert.Equal("Guardar 2 cuentas", Clean(SaveButton(page).TextContent));
        SaveButton(page).Click();

        page.WaitForAssertion(() => Assert.Single(Api.To("api/wealth/entries", "PUT")));
        var sent = Api.Body<AccountDayRequest>(Api.To("api/wealth/entries", "PUT").Single());
        Assert.Equal(new DateOnly(2026, 12, 13), sent.RecordedOn);
        Assert.Equal([(Bank.Id, 9_500_000m, 0m), (Fund.Id, 1_200_000m, 700_000m)], sent.Accounts!.Select(a => (a.AccountId!.Value, a.ValueBefore!.Value, a.Contribution!.Value)));
        page.WaitForAssertion(() => Assert.Contains("Se guardaron 2 cuentas.", page.Markup, StringComparison.Ordinal));
        Assert.Equal(2, Api.To("api/wealth").Count()); // reloaded: the latest values show
        Assert.All(page.FindAll(".balances-value input"), i => Assert.Equal("", i.GetAttribute("value") ?? ""));
    }

    [Fact]
    public void One_account_saved_says_so()
    {
        Api.Respond("api/wealth/entries", HttpStatusCode.NoContent, "PUT");
        var page = Open();

        Value(page, Loan, "9800000");
        Assert.Equal("Guardar 1 cuenta", Clean(SaveButton(page).TextContent));
        SaveButton(page).Click();

        page.WaitForAssertion(() => Assert.Contains("Se guardó 1 cuenta.", page.Markup, StringComparison.Ordinal));
    }

    [Fact]
    public void A_withdrawal_leaves_more_before()
    {
        Api.Respond("api/wealth/entries", HttpStatusCode.NoContent, "PUT");
        var page = Open();

        Value(page, Fund, "800000");
        Contribution(page, "-300000");
        SaveButton(page).Click();

        page.WaitForAssertion(() => Assert.Single(Api.To("api/wealth/entries", "PUT")));
        var sent = Api.Body<AccountDayRequest>(Api.To("api/wealth/entries", "PUT").Single()).Accounts!.Single();
        Assert.Equal((1_100_000m, -300_000m), (sent.ValueBefore!.Value, sent.Contribution!.Value));
    }

    // ---- A day that already has a record

    [Fact]
    public void An_account_noted_on_the_day_chosen_starts_from_that_record_and_saves_nothing_left_as_it_is()
    {
        var noted = Fund;
        Api.Answer("api/wealth/entries?on=2026-11-30", new List<AccountDayRecordResponse> { new(noted.Id, 1_000_000m, 500_000m) });
        Api.Respond("api/wealth/entries", HttpStatusCode.NoContent, "PUT");
        var page = Open();
        Assert.Empty(page.FindAll(".balances-same-day")); // today: nothing noted

        page.FindAll(".balances-day .chip").Single(c => c.TextContent == "Fin del mes pasado").Click();

        page.WaitForAssertion(() => Assert.Equal("Ya tiene un registro este día: lo reemplaza.", RowOf(page, noted).QuerySelector(".balances-same-day")!.TextContent));
        Assert.Equal(("1.500.000", "500.000"), (RowOf(page, noted).QuerySelector(".balances-value input")!.GetAttribute("value"), page.Find(".balances-contribution input").GetAttribute("value")));
        Assert.True(SaveButton(page).HasAttribute("disabled")); // as it was: nothing to save
        Contribution(page, "400000");
        SaveButton(page).Click();
        page.WaitForAssertion(() => Assert.Single(Api.To("api/wealth/entries", "PUT")));
        var sent = Api.Body<AccountDayRequest>(Api.To("api/wealth/entries", "PUT").Single()).Accounts!.Single();
        Assert.Equal((noted.Id, 1_100_000m, 400_000m), (sent.AccountId!.Value, sent.ValueBefore!.Value, sent.Contribution!.Value)); // its contribution kept, not 0
        page.FindAll(".balances-day .chip").Single(c => c.TextContent == "Hoy").Click();
        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".balances-same-day")));
    }

    [Fact]
    public void A_record_with_no_contribution_starts_with_none_and_typing_keeps_through_another_day()
    {
        var noted = Bank;
        Api.Answer("api/wealth/entries?on=2026-11-30", new List<AccountDayRecordResponse> { new(noted.Id, 9_200_000m, 0m) });
        var page = Open();
        Value(page, Fund, "1900000"); // typed: another day keeps it

        page.FindAll(".balances-day .chip").Single(c => c.TextContent == "Fin del mes pasado").Click();

        page.WaitForAssertion(() => Assert.Equal("9.200.000", RowOf(page, noted).QuerySelector(".balances-value input")!.GetAttribute("value")));
        Assert.Equal("1.900.000", RowOf(page, Fund).QuerySelector(".balances-value input")!.GetAttribute("value"));
        Assert.Equal("Guardar 1 cuenta", Clean(SaveButton(page).TextContent));
    }

    [Fact]
    public void A_row_typed_in_takes_the_day_s_record_contribution_and_says_it_replaces_it()
    {
        Api.Answer("api/wealth/entries?on=2026-11-30", new List<AccountDayRecordResponse> { new(Fund.Id, 1_000_000m, 500_000m) });
        Api.Respond("api/wealth/entries", HttpStatusCode.NoContent, "PUT");
        var page = Open();
        Value(page, Fund, "1900000"); // typed for today, which has no record

        page.FindAll(".balances-day .chip").Single(c => c.TextContent == "Fin del mes pasado").Click();

        page.WaitForAssertion(() => Assert.NotNull(RowOf(page, Fund).QuerySelector(".balances-same-day")));
        Assert.Equal(("1.900.000", "500.000"), (RowOf(page, Fund).QuerySelector(".balances-value input")!.GetAttribute("value"), page.Find(".balances-contribution input").GetAttribute("value")));
        SaveButton(page).Click();
        page.WaitForAssertion(() => Assert.Single(Api.To("api/wealth/entries", "PUT")));
        var sent = Api.Body<AccountDayRequest>(Api.To("api/wealth/entries", "PUT").Single()).Accounts!.Single();
        Assert.Equal((1_400_000m, 500_000m), (sent.ValueBefore!.Value, sent.Contribution!.Value)); // its contribution kept
    }

    [Fact]
    public void A_kept_contribution_of_an_account_no_longer_followed_shows_and_can_only_stay_or_go()
    {
        Api.Answer("api/wealth/entries?on=2026-12-13", new List<AccountDayRecordResponse> { new(Bank.Id, 2_000_000m, 1_000_000m) });
        var page = Open();
        var row = RowOf(page, Bank);
        page.WaitForAssertion(() => Assert.Equal("1.000.000", RowOf(page, Bank).QuerySelector(".balances-contribution input")!.GetAttribute("value")));

        RowOf(page, Bank).QuerySelector(".balances-contribution input")!.Input("900000");

        page.WaitForAssertion(() => Assert.Contains(RecordTexts.NotFollowed, RowOf(page, Bank).QuerySelector(".balances-contribution")!.TextContent, StringComparison.Ordinal));
        Assert.True(SaveButton(page).HasAttribute("disabled"));
        RowOf(page, Bank).QuerySelector(".balances-value input")!.Input("800000");
        RowOf(page, Bank).QuerySelector(".balances-contribution input")!.Input("1000000");
        page.WaitForAssertion(() => Assert.Contains(RecordTexts.ContributionOverValue, RowOf(page, Bank).QuerySelector(".balances-contribution")!.TextContent, StringComparison.Ordinal));
    }

    [Fact]
    public void Without_the_day_s_records_nothing_can_be_saved_until_they_are_read()
    {
        Api.Respond("api/wealth/entries?on=2026-12-13", HttpStatusCode.InternalServerError);
        var page = Open();
        Value(page, Bank, "9500000");

        Assert.Contains("No se pudo comprobar qué cuentas ya tienen un registro ese día", page.Find(".balances-day-unknown").TextContent, StringComparison.Ordinal);
        Assert.True(SaveButton(page).HasAttribute("disabled"));
        page.FindAll(".balances-day .chip").Single(c => c.TextContent == "Otra fecha").Click();
        page.WaitForAssertion(() => page.Find(".balances-date-field input"));
        page.Find(".balances-date-field input").Input("3/1"); // no date to check: the note goes
        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".balances-day-unknown")));
        Api.Answer("api/wealth/entries?on=2026-12-13", new List<AccountDayRecordResponse>());
        page.FindAll(".balances-day .chip").Single(c => c.TextContent == "Hoy").Click();
        page.WaitForAssertion(() => Assert.False(SaveButton(page).HasAttribute("disabled")));
        Assert.Empty(page.FindAll(".balances-day-unknown"));
    }

    [Fact]
    public void A_withdrawal_that_leaves_a_value_before_too_large_says_so()
    {
        var page = Open();

        Value(page, Fund, "999999999999");
        Contribution(page, "-1");

        page.WaitForAssertion(() => Assert.Contains("Hasta 2 decimales y 12 cifras.", page.Find(".balances-contribution").TextContent, StringComparison.Ordinal));
    }

    // ---- The budget's amount

    [Fact]
    public void The_budget_s_amount_for_the_date_s_month_is_offered_and_used_with_a_tap()
    {
        Api.Respond("api/wealth/entries", HttpStatusCode.NoContent, "PUT");
        var page = Open();
        Assert.Empty(page.FindAll(".balances-logged")); // nothing logged in December

        page.FindAll(".balances-day .chip").Single(c => c.TextContent == "Fin del mes pasado").Click();
        page.WaitForAssertion(() => Assert.Equal("Del presupuesto en noviembre: $ 700.000 Usar", Clean(page.Find(".balances-logged").TextContent)));
        page.Find(".balances-use").Click();

        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".balances-logged"))); // used: nothing more to offer
        Assert.Equal("700.000", page.Find(".balances-contribution input").GetAttribute("value"));
        Assert.True(SaveButton(page).HasAttribute("disabled")); // never saved by itself: the value today is still to type
        Value(page, Fund, "1900000");
        SaveButton(page).Click();
        page.WaitForAssertion(() => Assert.Single(Api.To("api/wealth/entries", "PUT")));
        Assert.Equal(new DateOnly(2026, 11, 30), Api.Body<AccountDayRequest>(Api.To("api/wealth/entries", "PUT").Single()).RecordedOn);
    }

    [Fact]
    public void A_late_answer_for_a_month_no_longer_chosen_is_left()
    {
        var november = Api.Hold("api/wealth/logged-contributions?month=2026-11");
        Api.Answer("api/wealth/logged-contributions?month=2026-12", new List<LoggedContributionResponse> { new(Fund.Id, 50_000m) });
        var page = Open();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll(".balances-logged")));

        page.FindAll(".balances-day .chip").Single(c => c.TextContent == "Fin del mes pasado").Click(); // November asked: held
        page.FindAll(".balances-day .chip").Single(c => c.TextContent == "Hoy").Click(); // back to December before it answers
        november.SetResult();
        page.WaitForAssertion(() => Assert.Contains("api/wealth/logged-contributions?month=2026-11", Api.Answered)); // answered: late, for a month no longer chosen
        Thread.Sleep(100); // and read by the page
        page.Render();

        Assert.Equal("Del presupuesto en diciembre: $ 50.000 Usar", Clean(page.Find(".balances-logged").TextContent));
    }

    [Fact]
    public void A_date_that_can_t_be_read_offers_nothing()
    {
        Api.Answer("api/wealth/logged-contributions?month=2026-12", new List<LoggedContributionResponse> { new(Fund.Id, 50_000m) });
        var page = Open();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll(".balances-logged")));

        page.FindAll(".balances-day .chip").Single(c => c.TextContent == "Otra fecha").Click();
        page.WaitForAssertion(() => page.Find(".balances-date-field input"));
        page.Find(".balances-date-field input").Input("3/1");

        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".balances-logged")));
        Assert.True(SaveButton(page).HasAttribute("disabled"));
    }

    [Fact]
    public void Without_the_budget_s_amounts_nothing_is_offered_and_they_are_asked_again_for_another_day()
    {
        Api.Respond("api/wealth/logged-contributions?month=2026-12", HttpStatusCode.InternalServerError);
        var page = Open();
        Assert.Empty(page.FindAll(".balances-logged"));
        Api.Answer("api/wealth/logged-contributions?month=2026-12", new List<LoggedContributionResponse> { new(Fund.Id, 50_000m) });

        page.FindAll(".balances-day .chip").Single(c => c.TextContent == "Fin del mes pasado").Click();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll(".balances-logged")));
        page.FindAll(".balances-day .chip").Single(c => c.TextContent == "Hoy").Click();

        page.WaitForAssertion(() => Assert.Contains("Del presupuesto en diciembre: $ 50.000", Spaces(page.Find(".balances-logged").TextContent), StringComparison.Ordinal));
        Assert.Equal(2, Api.To("api/wealth/logged-contributions?month=2026-12").Count());
        page.FindAll(".balances-day .chip").Single(c => c.TextContent == "Hoy").Click(); // the same month: not asked again
        Assert.Equal(2, Api.To("api/wealth/logged-contributions?month=2026-12").Count());
    }

    // ---- The month's savings, split

    private static readonly AccountResponse Low = Followed("Bajo", "Fondora", 0.05m);
    private static readonly AccountResponse High = Followed("Alto", "Fondora", 0.15m);
    private static readonly AccountResponse Pension = Followed("Pensión", "Banco", 0.30m);
    private static readonly AccountResponse Policy = Followed("Seguro", "Aseguradora", 0.20m) with { FixedMonthlyContribution = 300_000m };

    private static AccountResponse Followed(string name, string institution, decimal? xirr) =>
        Account(name, AccountKind.Investment, 1_100_000m) with { Institution = institution, FollowsReturn = true, Returns = Returns with { Xirr = xirr } };

    [Fact]
    public void The_month_s_savings_less_the_fixed_contributions_are_split_and_each_part_used_with_a_tap()
    {
        Api.Answer("api/wealth", Wealth(Bank with { FixedMonthlyContribution = 100_000m }, Low, High, Pension, Policy, Old with { FixedMonthlyContribution = 50_000m }));
        Api.Answer("api/overview/2026-12", Budget(12, (CategoryKind.Savings, 1_100_000m), (CategoryKind.Spending, 5_000_000m), (CategoryKind.Savings, 300_000.40m)));
        var page = Open();

        page.WaitForAssertion(() => Assert.Equal("1.000.000", SplitAmount(page))); // what is spent already doesn't count
        Assert.Equal("Repartir el ahorro de diciembre", page.Find(".balances-split h2").TextContent);
        Assert.Equal("Ahorro del mes: $ 1.400.000 · Aportes fijos: $ 400.000", Clean(page.Find(".balances-split-savings").TextContent));
        Assert.Empty(OffersOf(page, High)); // not calculated yet
        Assert.Equal("Calcular", Clean(CalculateButton(page).TextContent));
        Assert.Empty(page.FindAll(".balances-split-last"));

        CalculateButton(page).Click();

        page.WaitForAssertion(() => Assert.Equal(["Del reparto del ahorro: $ 62.500 Usar"], OffersOf(page, Low)));
        Assert.Equal(["Del reparto del ahorro: $ 187.500 Usar"], OffersOf(page, High));
        Assert.Equal(["Del reparto del ahorro: $ 750.000 Usar"], OffersOf(page, Pension));
        Assert.Equal(["Aporte fijo mensual: $ 300.000 Usar"], OffersOf(page, Policy));
        Assert.Empty(OffersOf(page, Bank)); // not followed: no contributions
        Assert.StartsWith("Último cálculo: 13 dic 2026", Clean(page.Find(".balances-split-last").TextContent), StringComparison.Ordinal);
        Assert.EndsWith("· $ 1.000.000", Clean(page.Find(".balances-split-last").TextContent), StringComparison.Ordinal);

        RowOf(page, High).QuerySelector(".balances-use")!.Click();

        page.WaitForAssertion(() => Assert.Empty(OffersOf(page, High)));
        Assert.Equal("187.500", RowOf(page, High).QuerySelector(".balances-contribution input")!.GetAttribute("value"));
        Assert.True(SaveButton(page).HasAttribute("disabled")); // never saved by itself
    }

    [Fact]
    public void The_parts_stay_as_calculated_through_a_save_until_calculated_again()
    {
        Api.Answer("api/wealth", Wealth(Low, High, Pension));
        Api.Answer("api/overview/2026-12", Budget(12, (CategoryKind.Savings, 1_000_000m)));
        Api.Respond("api/wealth/entries", HttpStatusCode.NoContent, "PUT");
        var page = Open();
        page.WaitForAssertion(() => Assert.False(CalculateButton(page).HasAttribute("disabled")));
        CalculateButton(page).Click();
        page.WaitForAssertion(() => Assert.NotEmpty(OffersOf(page, Pension)));

        Api.Answer("api/wealth", Wealth(Low, High, Pension with { Returns = Returns with { Xirr = 0.10m } })); // its new value moves its return
        Value(page, Low, "1200000");
        SaveButton(page).Click();

        page.WaitForAssertion(() => Assert.Equal(2, Api.To("api/overview/2026-12").Count())); // read again
        page.WaitForAssertion(() => Assert.Equal("1.000.000", SplitAmount(page)));
        Assert.Equal(["Del reparto del ahorro: $ 750.000 Usar"], OffersOf(page, Pension));
        Assert.Equal("Recalcular", Clean(CalculateButton(page).TextContent));
        CalculateButton(page).Click();
        page.WaitForAssertion(() => Assert.Equal(["Del reparto del ahorro: $ 500.000 Usar"], OffersOf(page, Pension)));
    }

    [Fact]
    public void Another_amount_and_its_parts_stay_with_their_month()
    {
        Api.Answer("api/wealth", Wealth(Low, High, Pension));
        Api.Answer("api/overview/2026-12", Budget(12, (CategoryKind.Savings, 1_000_000m)));
        Api.Answer("api/overview/2026-11", Budget(11, (CategoryKind.Savings, 400_000m)));
        var page = Open();

        page.Find(".balances-split-amount input").Input("2000000");
        CalculateButton(page).Click();
        page.WaitForAssertion(() => Assert.Equal(["Del reparto del ahorro: $ 1.500.000 Usar"], OffersOf(page, Pension)));

        page.FindAll(".balances-day .chip").Single(c => c.TextContent == "Fin del mes pasado").Click(); // November: its own
        page.WaitForAssertion(() => Assert.Equal("400.000", SplitAmount(page)));
        Assert.Empty(OffersOf(page, Pension));
        page.FindAll(".balances-day .chip").Single(c => c.TextContent == "Hoy").Click();
        page.WaitForAssertion(() => Assert.Equal("2.000.000", SplitAmount(page)));
        Assert.Equal(["Del reparto del ahorro: $ 1.500.000 Usar"], OffersOf(page, Pension));

        page.Find(".balances-split-amount input").Input(""); // emptied: nothing to calculate
        page.WaitForAssertion(() => Assert.True(CalculateButton(page).HasAttribute("disabled")));
    }

    [Theory]
    [InlineData("1000000000000", true)]
    [InlineData("0", false)]
    public void An_amount_that_can_t_be_split_can_t_be_calculated(string typed, bool refused)
    {
        Api.Answer("api/wealth", Wealth(Pension));
        var page = Open();

        page.Find(".balances-split-amount input").Input(typed);

        page.WaitForAssertion(() => Assert.True(CalculateButton(page).HasAttribute("disabled")));
        Assert.Equal(refused, page.Find(".balances-split-amount").TextContent.Contains("Hasta 2 decimales y 12 cifras.", StringComparison.Ordinal));
    }

    [Fact]
    public void Savings_that_can_t_be_read_say_so_and_an_amount_can_be_typed()
    {
        Api.Answer("api/wealth", Wealth(Pension));
        Api.Respond("api/overview/2026-12", HttpStatusCode.InternalServerError);
        var november = Api.Hold("api/overview/2026-11");
        var page = Open();
        page.WaitForAssertion(() => Assert.Equal("No se pudo leer el ahorro del presupuesto: escribe el monto.", page.Find(".balances-split-failed").TextContent));
        Assert.True(CalculateButton(page).HasAttribute("disabled"));

        page.Find(".balances-split-amount input").Input("100000");
        CalculateButton(page).Click();

        page.WaitForAssertion(() => Assert.Equal(["Del reparto del ahorro: $ 100.000 Usar"], OffersOf(page, Pension)));
        page.FindAll(".balances-day .chip").Single(c => c.TextContent == "Fin del mes pasado").Click(); // asked, not failed
        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".balances-split-failed")));
        november.SetResult();
    }

    [Fact]
    public void With_no_account_earning_it_says_there_is_nobody_to_split_between()
    {
        Api.Answer("api/wealth", Wealth(Followed("Nueva", "Fondora", null), Pension with { Returns = Returns with { Xirr = -0.1m } }));
        Api.Answer("api/overview/2026-12", Budget(12, (CategoryKind.Savings, 1_000_000m)));

        var page = Open();

        page.WaitForAssertion(() => Assert.Equal("Ahorro del mes: $ 1.000.000", Clean(page.Find(".balances-split-savings").TextContent)));
        Assert.Contains("Ninguna cuenta tiene una rentabilidad positiva", page.Find(".balances-split-nobody").TextContent, StringComparison.Ordinal);
        Assert.True(CalculateButton(page).HasAttribute("disabled"));
    }

    [Theory]
    [InlineData(200_000, true)]
    [InlineData(300_000, true)]
    [InlineData(300_001, false)]
    [InlineData(0, false)] // no savings: nothing was taken
    public void Fixed_contributions_that_take_all_the_savings_say_so(int savings, bool said)
    {
        Api.Answer("api/wealth", Wealth(Pension, Policy));
        Api.Answer("api/overview/2026-12", Budget(12, (CategoryKind.Savings, savings)));

        var page = Open();

        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll(".balances-split-savings")));
        Assert.Equal(said ? ["Los aportes fijos se llevan todo el ahorro del mes."] : [], page.FindAll(".balances-split-none").Select(n => n.TextContent));
    }

    [Fact]
    public void With_no_account_to_share_the_savings_there_is_no_split()
    {
        Api.Answer("api/wealth", Wealth(Bank, Policy, Pension with { Archived = true }));

        var page = Open();

        Assert.Empty(page.FindAll(".balances-split"));
        Assert.Equal(["Aporte fijo mensual: $ 300.000 Usar"], OffersOf(page, Policy));
    }

    [Fact]
    public void An_amount_the_budget_already_logged_is_offered_once()
    {
        Api.Answer("api/wealth", Wealth(Pension, Low, Policy));
        Api.Answer("api/overview/2026-12", Budget(12, (CategoryKind.Savings, 1_000_000m))); // 700.000 to split: 6 to 1
        Api.Answer("api/wealth/logged-contributions?month=2026-12", new List<LoggedContributionResponse> { new(Pension.Id, 600_000m), new(Low.Id, 90_000m), new(Policy.Id, 300_000m) });
        var page = Open();
        page.WaitForAssertion(() => Assert.False(CalculateButton(page).HasAttribute("disabled")));

        CalculateButton(page).Click();

        page.WaitForAssertion(() => Assert.Equal(["Del presupuesto en diciembre: $ 90.000 Usar", "Del reparto del ahorro: $ 100.000 Usar"], OffersOf(page, Low)));
        Assert.Equal(["Del presupuesto en diciembre: $ 600.000 Usar"], OffersOf(page, Pension));
        Assert.Equal(["Del presupuesto en diciembre: $ 300.000 Usar"], OffersOf(page, Policy));
    }

    [Fact]
    public void A_day_s_records_show_without_waiting_for_the_budget()
    {
        Api.Answer("api/wealth/entries?on=2026-11-30", new List<AccountDayRecordResponse> { new(Fund.Id, 1_000_000m, 500_000m) });
        var budget = Api.Hold("api/overview/2026-11");
        var logged = Api.Hold("api/wealth/logged-contributions?month=2026-11");
        var page = Open();
        Value(page, Fund, "1900000"); // typed for today

        page.FindAll(".balances-day .chip").Single(c => c.TextContent == "Fin del mes pasado").Click();

        page.WaitForAssertion(() => Assert.Equal("500.000", page.Find(".balances-contribution input").GetAttribute("value"))); // kept, not saved as 0
        Assert.NotNull(RowOf(page, Fund).QuerySelector(".balances-same-day"));
        Assert.False(SaveButton(page).HasAttribute("disabled"));
        page.Find(".balances-contribution input").Input(""); // taken out on purpose: the budget's late answer doesn't bring it back
        budget.SetResult();
        logged.SetResult();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll(".balances-logged")));
        Assert.Equal("", page.Find(".balances-contribution input").GetAttribute("value") ?? "");
    }

    [Fact]
    public void A_contribution_taken_from_a_day_s_record_goes_when_the_date_changes()
    {
        Api.Answer("api/wealth/entries?on=2026-11-30", new List<AccountDayRecordResponse> { new(Fund.Id, 1_000_000m, 500_000m) });
        var page = Open();
        Value(page, Fund, "1900000"); // typed for today, which has no record

        page.FindAll(".balances-day .chip").Single(c => c.TextContent == "Fin del mes pasado").Click();
        page.WaitForAssertion(() => Assert.Equal("500.000", ContributionOf(page)));
        page.FindAll(".balances-day .chip").Single(c => c.TextContent == "Hoy").Click();

        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".balances-same-day")));
        Assert.Equal("", ContributionOf(page)); // November's, not today's too
        Assert.Equal("1.900.000", RowOf(page, Fund).QuerySelector(".balances-value input")!.GetAttribute("value"));
    }

    [Fact]
    public void Another_day_s_record_gives_its_own_contribution_but_one_typed_stays()
    {
        Api.Answer("api/wealth/entries?on=2026-12-13", new List<AccountDayRecordResponse> { new(Fund.Id, 1_000_000m, 500_000m) });
        Api.Answer("api/wealth/entries?on=2026-11-30", new List<AccountDayRecordResponse> { new(Fund.Id, 900_000m, 200_000m) });
        var page = Open();
        page.WaitForAssertion(() => Assert.Equal("500.000", ContributionOf(page)));
        Value(page, Fund, "1900000"); // only its value

        page.FindAll(".balances-day .chip").Single(c => c.TextContent == "Fin del mes pasado").Click();
        page.WaitForAssertion(() => Assert.Equal("200.000", ContributionOf(page)));

        Contribution(page, "350000");
        page.FindAll(".balances-day .chip").Single(c => c.TextContent == "Hoy").Click();
        page.WaitForAssertion(() => Assert.False(SaveButton(page).HasAttribute("disabled")));
        Assert.Equal("350.000", ContributionOf(page));
    }

    [Fact]
    public void A_contribution_emptied_on_purpose_stays_so_when_the_same_day_is_read_again()
    {
        Api.Answer("api/wealth/entries?on=2026-12-13", new List<AccountDayRecordResponse> { new(Fund.Id, 1_000_000m, 500_000m) });
        Api.Respond("api/wealth/entries", HttpStatusCode.Conflict, "PUT");
        var page = Open();
        page.WaitForAssertion(() => Assert.Equal("500.000", ContributionOf(page)));
        Contribution(page, "");
        var records = Api.Hold("api/wealth/entries?on=2026-12-13");

        SaveButton(page).Click(); // refused: reloaded, the accounts first

        page.WaitForAssertion(() => Assert.Equal(2, Api.To("api/wealth").Count()));
        records.SetResult();
        page.WaitForAssertion(() => Assert.False(SaveButton(page).HasAttribute("disabled")));
        Assert.Equal("", ContributionOf(page));
        page.FindAll(".balances-day .chip").Single(c => c.TextContent == "Hoy").Click(); // the same day chosen again
        page.WaitForAssertion(() => Assert.False(SaveButton(page).HasAttribute("disabled")));
        Assert.Equal("", ContributionOf(page));
    }

    [Fact]
    public void A_day_s_records_that_come_once_the_date_can_t_be_read_are_left()
    {
        Api.Answer("api/wealth/entries?on=2026-12-13", new List<AccountDayRecordResponse> { new(Fund.Id, 1_000_000m, 500_000m) });
        var records = Api.Hold("api/wealth/entries?on=2026-12-13");
        var page = Open();
        page.FindAll(".balances-day .chip").Single(c => c.TextContent == "Otra fecha").Click();
        page.WaitForAssertion(() => page.Find(".balances-date-field input"));
        page.Find(".balances-date-field input").Input("3/1");

        records.SetResult();

        page.WaitForAssertion(() => Assert.Contains("api/wealth/entries?on=2026-12-13", Api.Answered));
        Thread.Sleep(100); // and read by the page
        page.Render();
        Assert.Empty(page.FindAll(".balances-same-day"));
        Assert.Equal("", ContributionOf(page));
    }

    private static string ContributionOf(IRenderedComponent<Routes> page) => page.Find(".balances-contribution input").GetAttribute("value") ?? "";

    [Fact]
    public void Until_a_day_s_records_are_read_nothing_can_be_saved()
    {
        var records = Api.Hold("api/wealth/entries?on=2026-11-30");
        var page = Open();
        Value(page, Fund, "1900000");
        page.WaitForAssertion(() => Assert.False(SaveButton(page).HasAttribute("disabled")));

        page.FindAll(".balances-day .chip").Single(c => c.TextContent == "Fin del mes pasado").Click();

        page.WaitForAssertion(() => Assert.True(SaveButton(page).HasAttribute("disabled")));
        records.SetResult();
        page.WaitForAssertion(() => Assert.False(SaveButton(page).HasAttribute("disabled")));
    }

    private static AngleSharp.Dom.IElement CalculateButton(IRenderedComponent<Routes> page) => page.Find(".balances-split-button");

    private static string? SplitAmount(IRenderedComponent<Routes> page) => page.Find(".balances-split-amount input").GetAttribute("value");

    private static IEnumerable<string> OffersOf(IRenderedComponent<Routes> page, AccountResponse account) =>
        RowOf(page, account).QuerySelectorAll(".balances-offer").Select(o => Clean(o.TextContent));

    // ---- What it checks itself

    [Theory]
    [InlineData(null, "700000", RecordTexts.ValueMissing)]
    [InlineData("500000", "700000", RecordTexts.ContributionOverValue)]
    [InlineData("500000", "1000000000000", "Hasta 2 decimales y 12 cifras.")]
    public void A_contribution_that_can_t_be_one_says_why_and_can_t_be_saved(string? value, string contribution, string message)
    {
        var page = Open();
        if (value is not null)
        {
            Value(page, Fund, value);
        }

        Contribution(page, contribution);

        page.WaitForAssertion(() => Assert.Contains(message, page.Find(".balances-contribution").TextContent, StringComparison.Ordinal));
        Assert.DoesNotContain("Antes del aporte", page.Find(".balances-contribution").TextContent, StringComparison.Ordinal);
        Assert.True(SaveButton(page).HasAttribute("disabled"));
    }

    [Fact]
    public void A_value_that_can_t_be_one_says_why_and_can_t_be_saved()
    {
        var page = Open();

        Value(page, Bank, "1000000000000");

        page.WaitForAssertion(() => Assert.Contains("Hasta 2 decimales y 12 cifras.", page.FindAll(".balances-value")[0].TextContent, StringComparison.Ordinal));
        Assert.True(SaveButton(page).HasAttribute("disabled"));
    }

    // ---- When saving is refused

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, "accounts[1].valueBefore", 1, "El aporte no puede ser mayor que el valor de hoy.", false)]
    [InlineData(HttpStatusCode.BadRequest, "accounts[1].contribution", 1, "Solo una cuenta que sigue su rentabilidad recibe aportes.", false)]
    public void A_refusal_about_an_account_shows_at_its_row_until_it_changes(HttpStatusCode status, string field, int row, string message, bool reloads)
    {
        Api.Raw("api/wealth/entries", status, FakeApi.Problem(field), "PUT");
        var page = Open();
        Value(page, Bank, "9500000");
        Value(page, Fund, "1900000");

        SaveButton(page).Click();

        var sent = new[] { Bank, Fund }[row];
        page.WaitForAssertion(() => Assert.Contains(message, RowOf(page, sent).QuerySelector(".balances-refused")!.TextContent, StringComparison.Ordinal));
        Assert.Single(page.FindAll(".balances-refused"));
        Assert.Equal(reloads ? 2 : 1, Api.To("api/wealth").Count());
        Value(page, sent, "100");
        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".balances-refused")));
    }

    [Fact]
    public void An_account_archived_meanwhile_is_named_as_its_row_goes()
    {
        Api.Raw("api/wealth/entries", HttpStatusCode.Conflict, FakeApi.Problem("accounts[0].accountId"), "PUT");
        var page = Open();
        Value(page, Bank, "9500000");
        Value(page, Fund, "1900000");
        Api.Answer("api/wealth", Wealth(Bank with { Archived = true }, Fund, Loan, Fresh, Old)); // archived meanwhile

        SaveButton(page).Click();

        page.WaitForAssertion(() => Assert.Contains("«Cuenta de ahorros»: Esta cuenta se archivó: restáurala para cambiar sus registros.", page.Markup, StringComparison.Ordinal));
        page.WaitForAssertion(() => Assert.DoesNotContain(page.FindAll(".balances-name"), n => n.TextContent == "Cuenta de ahorros"));
        Assert.Equal("Guardar 1 cuenta", Clean(SaveButton(page).TextContent)); // what was typed for the others stays
    }

    [Fact]
    public void A_refused_contribution_goes_once_it_changes()
    {
        Api.Raw("api/wealth/entries", HttpStatusCode.BadRequest, FakeApi.Problem("accounts[0].contribution"), "PUT");
        var page = Open();
        Value(page, Fund, "1900000");
        Contribution(page, "700000");
        SaveButton(page).Click();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll(".balances-refused")));

        Contribution(page, "600000");

        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".balances-refused")));
    }

    [Fact]
    public void A_refused_date_shows_at_the_date_until_it_changes()
    {
        Api.Raw("api/wealth/entries", HttpStatusCode.BadRequest, FakeApi.Problem("recordedOn"), "PUT");
        var page = Open();
        Value(page, Bank, "9500000");

        SaveButton(page).Click();

        page.WaitForAssertion(() => Assert.Contains(RuleTexts.DateUntilToday, page.Find(".balances-date-field").TextContent, StringComparison.Ordinal));
        page.FindAll(".balances-day .chip").Single(c => c.TextContent == "Fin del mes pasado").Click();
        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".balances-date-field .mud-input-error")));
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError, "No se pudieron guardar los saldos. Inténtalo de nuevo.")]
    [InlineData(HttpStatusCode.Forbidden, "Ya no puedes cambiar los registros.")]
    [InlineData(HttpStatusCode.Conflict, "Esta cuenta se archivó: restáurala para cambiar sus registros.")]
    public void Another_refusal_says_why_and_keeps_what_was_typed(HttpStatusCode status, string message)
    {
        Api.Raw("api/wealth/entries", status, FakeApi.Problem(null), "PUT");
        var page = Open();
        Value(page, Bank, "9500000");

        SaveButton(page).Click();

        page.WaitForAssertion(() => Assert.Contains(message, page.Markup, StringComparison.Ordinal));
        Assert.Equal("9.500.000", page.FindAll(".balances-value input")[0].GetAttribute("value"));
    }

    [Fact]
    public void While_saving_it_can_t_save_twice()
    {
        var release = Api.Hold("api/wealth/entries", "PUT");
        Api.Respond("api/wealth/entries", HttpStatusCode.NoContent, "PUT");
        var page = Open();
        Value(page, Bank, "9500000");

        SaveButton(page).Click();

        page.WaitForAssertion(() => Assert.True(SaveButton(page).HasAttribute("disabled")));
        Assert.True(page.Find(".balances-fields").HasAttribute("disabled")); // nor type what would be lost
        release.SetResult();
        page.WaitForAssertion(() => Assert.Contains("Se guardó 1 cuenta.", page.Markup, StringComparison.Ordinal));
        page.WaitForAssertion(() => Assert.False(page.Find(".balances-fields").HasAttribute("disabled")));
        Assert.Single(Api.To("api/wealth/entries", "PUT"));
    }

    // ---- Helpers

    private static AngleSharp.Dom.IElement SaveButton(IRenderedComponent<Routes> page) => page.Find(".balances-save");

    private static AngleSharp.Dom.IElement RowOf(IRenderedComponent<Routes> page, AccountResponse account) =>
        page.FindAll(".balances-row").Single(r => r.QuerySelector(".balances-name")!.TextContent == account.Name);

    private static void Value(IRenderedComponent<Routes> page, AccountResponse account, string typed) =>
        RowOf(page, account).QuerySelector(".balances-value input")!.Input(typed);

    private static void Contribution(IRenderedComponent<Routes> page, string typed) => page.Find(".balances-contribution input").Input(typed);

    private IRenderedComponent<Routes> Open()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("/wealth/update");
        var page = Render<Routes>();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll(".balances-date")));
        return page;
    }
}
