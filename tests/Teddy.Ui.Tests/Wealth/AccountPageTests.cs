using System.Net;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Teddy.Contracts.Auth;
using Teddy.Contracts.Wealth;
using Teddy.Domain.Accounts;
using Teddy.Ui.Shell;
using Teddy.Ui.Wealth;

namespace Teddy.Ui.Tests.Wealth;

/// <summary>An account's page on «Patrimonio» (D35, #180). Today is 13 December 2026 (UTC). Names and amounts are made up (D12).</summary>
public class AccountPageTests : UiTestContext
{
    private static readonly Guid Id = Guid.CreateVersion7();
    private static readonly string Path = $"api/wealth/accounts/{Id}";
    private static readonly ReturnsResponse Returns = new(1_500_000m, 1_650_000m, 150_000m, 0.1m, 0.089m, null, 0.075m, 0.059m, 0.068m);

    private static readonly AccountResponse Fund = new(
        Id, "Conservador", AccountKind.Investment, "Fondora", Member.MemberId, true, null, false, new(2026, 12, 1), 1_650_000m, Returns, 1_600_000m);

    private static readonly AccountEntryResponse First = Entry(new(2026, 1, 10), 0m, 1_000_000m);
    private static readonly AccountEntryResponse Second = Entry(new(2026, 6, 10), 1_020_000m, 500_000m);
    private static readonly AccountEntryResponse Third = Entry(new(2026, 12, 1), 1_650_000m, 0m);

    // Twelve months, January to December 2026.
    private static readonly InvestedMonthResponse[] Months =
        [.. Enumerable.Range(0, 12).Select(i => new InvestedMonthResponse(new DateOnly(2026, 1, 1).AddMonths(i), i < 5 ? 1_000_000m : 1_500_000m, 1_000_000m + (i * 50_000m)))];

    private static AccountEntryResponse Entry(DateOnly on, decimal before, decimal contribution) =>
        new(Guid.CreateVersion7(), on, before, contribution, before + contribution, Member.MemberId, Now);

    private static AccountDetailResponse Followed() => new(
        Fund, [new(First, 0m, null, null, null), new(Second, 20_000m, 0.042m, 20_000m, 0.02m), new(Third, 150_000m, 0.089m, 130_000m, 0.0855m)], Months);

    private static AccountDetailResponse NotFollowed(AccountKind kind = AccountKind.Bank) => new(
        Fund with { Kind = kind, Institution = null, OwnerMemberId = null, FollowsReturn = false, Returns = null },
        [new(First with { ValueBefore = 900_000m, Contribution = 0m, ValueAfter = 900_000m }, null, null, null, null)],
        Months[..3]);

    public AccountPageTests()
    {
        Api.Answer("api/members/names", new List<FamilyMemberResponse> { new(Member.MemberId, "Ana", true, "#7FB2FF") });
        Api.Answer(Path, Followed());
    }

    // ---- What it shows

    [Fact]
    public void A_followed_account_shows_its_figures_its_chart_and_its_records_newest_first()
    {
        var page = Open();

        Assert.Equal("Conservador", page.Find("h1").TextContent);
        Assert.Equal("Inversión · Fondora · Ana", Clean(page.Find(".account-subtitle").TextContent));
        Assert.Equal("wealth/investments", page.Find(".account-back").GetAttribute("href"));
        Assert.Equal(("Valor", "$ 1.650.000"), (Text(page, ".stat-label"), Text(page, ".account-value")));
        Assert.Equal("Aportado $ 1.500.000 · Ganancia + $ 150.000 (+10,0 %)", Text(page, ".account-caption"));
        Assert.Equal(("8,9 %", "—", "7,5 %"), (Text(page, ".rates-xirr"), Text(page, ".rates-recent-xirr"), Text(page, ".rates-twelve-months-xirr")));
        Assert.Equal(["Volatilidad 5,9 %", "Volatilidad 6,8 %"], page.FindAll(".rates-volatility").Select(v => Spaces(v.TextContent))); // since the start, and the last 12 months
        Assert.Equal(12, page.FindAll(".line-chart-point.line-chart-reference").Count); // what was put in, too
        Assert.Equal(
            ["Fecha Valor antes Aporte Valor después Cambio Ganancia total XIRR Acciones",
             "01/12/2026 $ 1.650.000 — $ 1.650.000 + $ 130.000+8,6 % + $ 150.000 8,9 %",
             "10/06/2026 $ 1.020.000 + $ 500.000 $ 1.520.000Aporte + $ 500.000 + $ 20.000+2,0 % + $ 20.000 4,2 %",
             "10/01/2026 $ 0 + $ 1.000.000 $ 1.000.000Aporte + $ 1.000.000 — + $ 0 —"],
            Rows(page));
    }

    [Fact]
    public void Only_a_record_s_change_is_green_or_red()
    {
        Api.Answer(Path, Followed() with
        {
            Entries = [new(First, 0m, null, null, null), new(Second, 20_000m, null, -5_000m, -0.005m), new(Third, 150_000m, null, 130_000m, null)],
        });

        var page = Open();

        Assert.Equal(["up", "down", "flat"], page.FindAll(".account-change").Select(c => c.ClassList[^1])); // newest first
        Assert.Equal(["+ $ 130.000", "− $ 5.000−0,5 %", "—"], page.FindAll(".account-change").Select(c => Clean(c.TextContent))); // no share, the first
        Assert.Equal(2, page.FindAll(".account-records-table .up, .account-records-table .down").Count);
    }

    [Fact]
    public void Another_account_shows_its_value_when_last_noted_and_its_values()
    {
        Api.Answer(Path, NotFollowed());

        var page = Open();

        Assert.Equal("Cuenta bancaria · Familia", Clean(page.Find(".account-subtitle").TextContent));
        Assert.Equal("wealth", page.Find(".account-back").GetAttribute("href"));
        Assert.Equal("Anotado el 01/12/2026", Text(page, ".account-caption"));
        Assert.Empty(page.FindAll(".investments-rates, .line-chart-reference, .line-chart-legend"));
        Assert.Equal(3, page.FindAll(".line-chart-point").Count);
        Assert.Equal(["Fecha Valor Acciones", "10/01/2026 $ 900.000"], Rows(page));
    }

    [Fact]
    public void A_debt_reads_as_what_is_owed()
    {
        Api.Answer(Path, NotFollowed(AccountKind.Debt));

        var page = Open();

        Assert.Equal("Lo que se debe", Text(page, ".stat-label"));
        Assert.Equal("Lo que se debe", Clean(page.FindAll(".account-records-table th")[1].TextContent));
    }

    [Fact]
    public void With_no_records_it_says_how_to_note_the_first_and_draws_no_chart()
    {
        Api.Answer(Path, new AccountDetailResponse(Fund with { LatestOn = null, Returns = null, FollowsReturn = false }, [], []));

        var page = Open();

        Assert.Equal("Aún sin registros", Text(page, ".account-caption"));
        Assert.Equal("Aún no hay registros. Anota el primero con «Nuevo registro».", Text(page, ".account-records-empty"));
        Assert.Empty(page.FindAll(".line-chart, .wealth-periods, .account-records-table"));
    }

    [Fact]
    public void A_followed_account_with_no_records_says_so()
    {
        Api.Answer(Path, new AccountDetailResponse(Fund with { LatestOn = null, Returns = new(0m, 0m, 0m, null, null, null, null, null, null) }, [], []));

        var page = Open();

        Assert.Equal("Aún sin registros", Text(page, ".account-caption"));
    }

    [Fact]
    public void Another_account_s_page_shows_only_once_it_has_loaded()
    {
        var other = Guid.CreateVersion7();
        var release = Api.Hold($"api/wealth/accounts/{other}");
        Api.Answer($"api/wealth/accounts/{other}", NotFollowed() with { Account = NotFollowed().Account with { Id = other, Name = "Banco" } });
        var page = Open();

        Services.GetRequiredService<NavigationManager>().NavigateTo(AccountPage.Address(other));

        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".account-hero"))); // not the last account's, meanwhile
        release.SetResult();
        page.WaitForAssertion(() => Assert.Equal("Banco", page.Find("h1").TextContent));
    }

    [Fact]
    public void An_archived_account_s_name_opens_its_page_too()
    {
        var archived = Fund with { Id = Guid.CreateVersion7(), Name = "Vieja", FollowsReturn = false, Returns = null, Archived = true, Value = 0m };
        Api.Answer("api/me", Member with { Role = Teddy.Domain.Members.MemberRole.Admin });
        Api.Answer("api/wealth", new WealthResponse(1m, [Fund, archived], Returns, [new("Fondora", [Fund.Id], Returns)], [new(new(2026, 12, 1), 1m)], [Months[^1]]));
        Services.GetRequiredService<NavigationManager>().NavigateTo("/wealth");
        var page = Render<Routes>();
        page.WaitForAssertion(() => page.Find(".wealth-show-archived input"));

        page.Find(".wealth-show-archived input").Change(true);

        Assert.Equal($"wealth/accounts/{archived.Id}", page.Find(".wealth-archived .wealth-account-link").GetAttribute("href"));
    }

    [Fact]
    public void An_archived_account_s_records_stay_as_they_are()
    {
        Api.Answer(Path, Followed() with { Account = Fund with { Archived = true } });

        var page = Open();

        Assert.Contains("Archivado", page.Find(".account-subtitle").TextContent, StringComparison.Ordinal);
        Assert.Empty(page.FindAll(".account-add-entry, .account-records-table .wealth-actions"));

        Api.Answer(Path, new AccountDetailResponse(Fund with { Archived = true }, [], []));
        page.Find("button[aria-label='Actualizar']").Click();
        page.WaitForAssertion(() => Assert.Equal("No tiene registros.", Text(page, ".account-records-empty")));
    }

    [Fact]
    public void The_period_chosen_sets_the_chart_s_months()
    {
        Api.Answer(Path, Followed() with { Months = [.. Enumerable.Range(0, 15).Select(i => new InvestedMonthResponse(new DateOnly(2025, 10, 1).AddMonths(i), 1m, 1m + i))] });
        var page = Open();
        Assert.Equal(12, page.FindAll(".line-chart-point.line-chart-main").Count);

        page.FindAll(".wealth-periods .mud-radio").Single(r => r.TextContent.Trim() == "Todo").QuerySelector("input")!.Click();

        page.WaitForAssertion(() => Assert.Equal(15, page.FindAll(".line-chart-point.line-chart-main").Count));
    }

    [Fact]
    public void The_all_zero_id_is_an_account_that_can_t_be_loaded_too()
    {
        Api.Respond($"api/wealth/accounts/{Guid.Empty}", HttpStatusCode.NotFound);
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/wealth/accounts/{Guid.Empty}");

        var page = Render<Routes>();

        page.WaitForAssertion(() => Assert.Contains("No se pudo cargar la cuenta.", page.Markup, StringComparison.Ordinal));
    }

    [Fact]
    public void An_account_that_can_t_be_loaded_says_so()
    {
        Api.Respond(Path, HttpStatusCode.NotFound);

        var page = Navigate();

        page.WaitForAssertion(() => Assert.Contains("No se pudo cargar la cuenta.", page.Markup, StringComparison.Ordinal));
        Assert.Equal("wealth", page.Find(".account-back").GetAttribute("href"));
    }

    [Fact]
    public void Each_account_s_name_on_the_tabs_opens_its_page()
    {
        var bank = Fund with { Id = Guid.CreateVersion7(), Name = "Banco", Kind = AccountKind.Bank, Institution = null, FollowsReturn = false, Returns = null };
        Api.Answer("api/wealth", new WealthResponse(1m, [Fund, bank], Returns, [new("Fondora", [Fund.Id], Returns)], [new(new(2026, 12, 1), 1m)], [Months[^1]]));
        Services.GetRequiredService<NavigationManager>().NavigateTo("/wealth");
        var page = Render<Routes>();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll(".wealth-account-link")));

        Assert.Equal([$"wealth/accounts/{Fund.Id}", $"wealth/accounts/{bank.Id}"], page.FindAll(".wealth-account-link").Select(a => a.GetAttribute("href")).Order());
        page.Find("#wealth-tab-investments").Click();
        page.WaitForAssertion(() => Assert.Equal($"wealth/accounts/{Fund.Id}", page.Find(".investments-group .wealth-account-link").GetAttribute("href")));
    }

    // ---- Adding, editing and deleting a record

    [Fact]
    public void A_record_is_added_for_today_with_its_contribution_and_the_value_after_shown()
    {
        Api.Answer("api/wealth/entries", Third, "POST", HttpStatusCode.Created);
        var page = Open();

        page.Find(".account-add-entry").Click();
        page.WaitForAssertion(() => page.Find(".mud-dialog .account-entry-value input"));
        Assert.Equal("Valor antes del aporte", Clean(page.Find(".mud-dialog .account-entry-value label").TextContent));
        Assert.Contains("Domingo 13/12/2026", page.Find(".mud-dialog .day-choice-shown").TextContent, StringComparison.Ordinal);
        page.Find(".mud-dialog .account-entry-value input").Input("1700000");
        page.Find(".mud-dialog .account-entry-contribution input").Input("200000");
        page.WaitForAssertion(() => Assert.Contains("Valor después: $ 1.900.000", Spaces(page.Find(".mud-dialog .account-entry-contribution").TextContent), StringComparison.Ordinal));
        DialogButton(page, "Agregar");

        page.WaitForAssertion(() => Assert.Single(Api.To("api/wealth/entries", "POST")));
        var sent = Api.Body<AccountEntryRequest>(Api.To("api/wealth/entries", "POST").Single());
        Assert.Equal((Id, (DateOnly?)new DateOnly(2026, 12, 13), (decimal?)1_700_000m, (decimal?)200_000m), (sent.AccountId!.Value, sent.RecordedOn, sent.ValueBefore, sent.Contribution));
        Assert.Equal(7, sent.Id!.Value.Version);
        page.WaitForAssertion(() => Assert.Equal(2, Api.To(Path).Count())); // reloaded
    }

    [Fact]
    public void Another_account_s_record_is_its_value_alone()
    {
        Api.Answer(Path, NotFollowed());
        Api.Answer("api/wealth/entries", Third, "POST", HttpStatusCode.Created);
        var page = Open();

        page.Find(".account-add-entry").Click();
        page.WaitForAssertion(() => page.Find(".mud-dialog .account-entry-value input"));
        Assert.Empty(page.FindAll(".mud-dialog .account-entry-contribution"));
        Assert.Equal("Valor", Clean(page.Find(".mud-dialog .account-entry-value label").TextContent));
        page.Find(".mud-dialog .account-entry-value input").Input("950000");
        DialogButton(page, "Agregar");

        page.WaitForAssertion(() => Assert.Single(Api.To("api/wealth/entries", "POST")));
        Assert.Equal(0m, Api.Body<AccountEntryRequest>(Api.To("api/wealth/entries", "POST").Single()).Contribution);
    }

    [Fact]
    public void A_debt_s_record_asks_what_is_owed()
    {
        Api.Answer(Path, NotFollowed(AccountKind.Debt));
        var page = Open();

        page.Find(".account-add-entry").Click();

        page.WaitForAssertion(() => Assert.Equal("Lo que se debe", Clean(page.Find(".mud-dialog .account-entry-value label").TextContent)));
    }

    [Fact]
    public void A_save_that_gets_no_answer_is_sent_again_with_the_same_id()
    {
        Api.TimesOut("api/wealth/entries", "POST");
        var page = Open();
        page.Find(".account-add-entry").Click();
        page.WaitForAssertion(() => page.Find(".mud-dialog .account-entry-value input"));
        page.Find(".mud-dialog .account-entry-value input").Input("1700000");

        DialogButton(page, "Agregar");
        page.WaitForAssertion(() => Assert.Contains("No se pudo agregar el registro. Inténtalo de nuevo.", page.Find(".mud-dialog .general-error").TextContent, StringComparison.Ordinal));
        Api.Answer("api/wealth/entries", Third, "POST"); // it had been saved: the retry gets it back
        DialogButton(page, "Agregar");

        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".mud-dialog")));
        var ids = Api.To("api/wealth/entries", "POST").Select(r => Api.Body<AccountEntryRequest>(r).Id).ToList();
        Assert.Equal(2, ids.Count);
        Assert.Equal(ids[0], ids[1]);
    }

    [Fact]
    public void A_record_is_edited_from_its_values()
    {
        Api.Respond($"api/wealth/entries/{Second.Id}", HttpStatusCode.NoContent, "PUT");
        var page = Open();

        MenuAction(page, "Acciones: registro del 10/06/2026", "Editar");
        page.WaitForAssertion(() => Assert.Equal("1.020.000", page.Find(".mud-dialog .account-entry-value input").GetAttribute("value")));
        Assert.Equal("Registro del 10/06/2026", Clean(page.Find(".mud-dialog .mud-dialog-title").TextContent));
        Assert.Equal("500.000", page.Find(".mud-dialog .account-entry-contribution input").GetAttribute("value"));
        page.Find(".mud-dialog .account-entry-contribution input").Input("-20000");
        DialogButton(page, "Guardar");

        page.WaitForAssertion(() => Assert.Single(Api.To($"api/wealth/entries/{Second.Id}", "PUT")));
        Assert.Equal(new EditAccountEntryRequest(new DateOnly(2026, 6, 10), 1_020_000m, -20_000m), Api.Body<EditAccountEntryRequest>(Api.To($"api/wealth/entries/{Second.Id}", "PUT").Single()));
    }

    [Fact]
    public void A_record_with_a_contribution_kept_from_when_the_account_was_followed_still_shows_it()
    {
        Api.Answer(Path, NotFollowed() with { Entries = [new(Second, null, null, null, null)] });
        Api.Respond($"api/wealth/entries/{Second.Id}", HttpStatusCode.NoContent, "PUT");
        var page = Open();

        MenuAction(page, "Acciones: registro del 10/06/2026", "Editar");
        page.WaitForAssertion(() => Assert.Equal("500.000", page.Find(".mud-dialog .account-entry-contribution input").GetAttribute("value")));
        DialogButton(page, "Guardar");

        page.WaitForAssertion(() => Assert.Single(Api.To($"api/wealth/entries/{Second.Id}", "PUT")));
        Assert.Equal(500_000m, Api.Body<EditAccountEntryRequest>(Api.To($"api/wealth/entries/{Second.Id}", "PUT").Single()).Contribution);
    }

    [Fact]
    public void A_record_with_no_contribution_opens_with_none_and_cancelling_sends_nothing()
    {
        var page = Open();

        MenuAction(page, "Acciones: registro del 01/12/2026", "Editar");
        page.WaitForAssertion(() => Assert.Equal("1.650.000", page.Find(".mud-dialog .account-entry-value input").GetAttribute("value")));
        Assert.Equal("", page.Find(".mud-dialog .account-entry-contribution input").GetAttribute("value") ?? "");
        DialogButton(page, "Cancelar");

        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".mud-dialog")));
        Assert.Empty(Api.To($"api/wealth/entries/{Third.Id}", "PUT"));
    }

    [Fact]
    public void Clearing_a_contribution_saves_none()
    {
        Api.Respond($"api/wealth/entries/{Second.Id}", HttpStatusCode.NoContent, "PUT");
        var page = Open();
        MenuAction(page, "Acciones: registro del 10/06/2026", "Editar");
        page.WaitForAssertion(() => page.Find(".mud-dialog .account-entry-contribution input"));

        page.Find(".mud-dialog .account-entry-contribution input").Input("");
        page.WaitForAssertion(() => Assert.Contains("Valor después: $ 1.020.000", Spaces(page.Find(".mud-dialog .account-entry-contribution").TextContent), StringComparison.Ordinal));
        DialogButton(page, "Guardar");

        page.WaitForAssertion(() => Assert.Single(Api.To($"api/wealth/entries/{Second.Id}", "PUT")));
        Assert.Equal(0m, Api.Body<EditAccountEntryRequest>(Api.To($"api/wealth/entries/{Second.Id}", "PUT").Single()).Contribution);
    }

    [Fact]
    public void Deleting_a_record_asks_first()
    {
        Api.Respond($"api/wealth/entries/{Second.Id}", HttpStatusCode.NoContent, "DELETE");
        var page = Open();

        MenuAction(page, "Acciones: registro del 10/06/2026", "Eliminar");
        page.WaitForAssertion(() => Assert.Contains("¿Eliminar el registro del 10/06/2026?", page.Find(".mud-dialog").TextContent, StringComparison.Ordinal));
        DialogButton(page, "Cancelar");
        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".mud-dialog")));
        Assert.Empty(Api.To($"api/wealth/entries/{Second.Id}", "DELETE"));

        MenuAction(page, "Acciones: registro del 10/06/2026", "Eliminar");
        DialogButton(page, "Eliminar");

        page.WaitForAssertion(() => Assert.Single(Api.To($"api/wealth/entries/{Second.Id}", "DELETE")));
        page.WaitForAssertion(() => Assert.Equal(2, Api.To(Path).Count()));
    }

    // ---- What the form checks itself

    [Fact]
    public void Today_is_the_family_s_whatever_the_device_s_date()
    {
        Clock.SetUtcNow(new DateTimeOffset(2026, 12, 14, 3, 0, 0, TimeSpan.Zero)); // still 13 December in Bogotá
        var page = Open();

        page.Find(".account-add-entry").Click();

        page.WaitForAssertion(() => Assert.Contains("Domingo 13/12/2026", page.Find(".mud-dialog .day-choice-shown").TextContent, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("14/12/2026")]
    [InlineData("01/01/2028")] // beyond a year ahead too: the same rule
    [InlineData("31/12/1999")]
    public void A_day_that_hasn_t_happened_or_before_2000_can_t_be_saved(string typed)
    {
        var page = Open();
        page.Find(".account-add-entry").Click();
        page.WaitForAssertion(() => page.Find(".mud-dialog .account-entry-value input"));
        page.Find(".mud-dialog .account-entry-value input").Input("1700000");
        page.FindAll(".mud-dialog .account-entry-day .chip").Single(c => c.TextContent == "Otra fecha").Click();
        page.WaitForAssertion(() => page.Find(".mud-dialog .account-entry-date input"));

        page.Find(".mud-dialog .account-entry-date input").Input(typed);

        page.WaitForAssertion(() => Assert.Contains(RuleTexts.DateUntilToday, page.Find(".mud-dialog .account-entry-date").TextContent, StringComparison.Ordinal));
        Assert.True(DialogButtonElement(page, "Agregar").HasAttribute("disabled"));
    }

    [Fact]
    public void A_contribution_kept_from_when_the_account_was_followed_can_only_stay_or_go()
    {
        Api.Answer(Path, NotFollowed() with { Entries = [new(Second, null, null, null, null)] });
        var page = Open();
        MenuAction(page, "Acciones: registro del 10/06/2026", "Editar");
        page.WaitForAssertion(() => page.Find(".mud-dialog .account-entry-contribution input"));

        page.Find(".mud-dialog .account-entry-contribution input").Input("400000");

        page.WaitForAssertion(() => Assert.Contains(RecordTexts.NotFollowed, page.Find(".mud-dialog .account-entry-contribution").TextContent, StringComparison.Ordinal));
        Assert.True(DialogButtonElement(page, "Guardar").HasAttribute("disabled"));
        page.Find(".mud-dialog .account-entry-contribution input").Input("");
        page.WaitForAssertion(() => Assert.False(DialogButtonElement(page, "Guardar").HasAttribute("disabled")));
    }

    [Fact]
    public void A_withdrawal_s_limit_waits_for_the_value_before()
    {
        var page = Open();
        page.Find(".account-add-entry").Click();
        page.WaitForAssertion(() => page.Find(".mud-dialog .account-entry-contribution input"));

        page.Find(".mud-dialog .account-entry-contribution input").Input("-50000");

        Assert.DoesNotContain(RecordTexts.Withdrawal, page.Find(".mud-dialog .account-entry-contribution").TextContent, StringComparison.Ordinal);
        page.Find(".mud-dialog .account-entry-value input").Input("10000");
        page.WaitForAssertion(() => Assert.Contains(RecordTexts.Withdrawal, page.Find(".mud-dialog .account-entry-contribution").TextContent, StringComparison.Ordinal));
    }

    [Fact]
    public void A_day_after_today_can_t_be_saved()
    {
        var page = Open();
        page.Find(".account-add-entry").Click();
        page.WaitForAssertion(() => page.Find(".mud-dialog .account-entry-value input"));
        page.Find(".mud-dialog .account-entry-value input").Input("1700000");

        page.FindAll(".mud-dialog .account-entry-day .chip").Single(c => c.TextContent == "Otra fecha").Click();
        page.WaitForAssertion(() => page.Find(".mud-dialog .account-entry-date input"));
        page.Find(".mud-dialog .account-entry-date input").Input("14/12/2026");

        page.WaitForAssertion(() => Assert.Contains(RuleTexts.DateUntilToday, page.Find(".mud-dialog .account-entry-date").TextContent, StringComparison.Ordinal));
        Assert.True(DialogButtonElement(page, "Agregar").HasAttribute("disabled"));
        page.Find(".mud-dialog .account-entry-date input").Input("13/12/2026");
        page.WaitForAssertion(() => Assert.False(DialogButtonElement(page, "Agregar").HasAttribute("disabled")));
    }

    [Theory]
    [InlineData("1700000", "-1800000", RecordTexts.Withdrawal)]
    [InlineData("1700000", "1000000000000", "Hasta 2 decimales y 12 cifras.")]
    public void A_contribution_that_can_t_be_one_says_why_and_can_t_be_saved(string before, string contribution, string message)
    {
        var page = Open();
        page.Find(".account-add-entry").Click();
        page.WaitForAssertion(() => page.Find(".mud-dialog .account-entry-value input"));

        page.Find(".mud-dialog .account-entry-value input").Input(before);
        page.Find(".mud-dialog .account-entry-contribution input").Input(contribution);

        page.WaitForAssertion(() => Assert.Contains(message, page.Find(".mud-dialog .account-entry-contribution").TextContent, StringComparison.Ordinal));
        Assert.DoesNotContain("Valor después", page.Find(".mud-dialog .account-entry-contribution").TextContent, StringComparison.Ordinal);
        Assert.True(DialogButtonElement(page, "Agregar").HasAttribute("disabled"));
    }

    [Theory]
    [InlineData("1000000000000", "Hasta 2 decimales y 12 cifras.")]
    [InlineData("3-5", RecordTexts.ValueBefore)] // a sum's result below 0 (#224)
    public void A_value_that_can_t_be_one_says_why_and_none_can_t_be_saved(string value, string message)
    {
        var page = Open();
        page.Find(".account-add-entry").Click();
        page.WaitForAssertion(() => page.Find(".mud-dialog .account-entry-value input"));
        Assert.True(DialogButtonElement(page, "Agregar").HasAttribute("disabled")); // no value yet

        page.Find(".mud-dialog .account-entry-value input").Input(value);

        page.WaitForAssertion(() => Assert.Contains(message, page.Find(".mud-dialog .account-entry-value").TextContent, StringComparison.Ordinal));
        Assert.True(DialogButtonElement(page, "Agregar").HasAttribute("disabled"));
    }

    // ---- When a change is refused

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, "recordedOn", ".account-entry-date", "Una fecha desde el 1 de enero de 2000 hasta hoy.", false)]
    [InlineData(HttpStatusCode.Conflict, "recordedOn", ".account-entry-date", "Esta cuenta ya tiene un registro ese día: elige otro día, o edita ese registro.", true)]
    [InlineData(HttpStatusCode.BadRequest, "valueBefore", ".account-entry-value", "Un valor es 0 o más. Hasta 2 decimales y 12 cifras.", false)]
    [InlineData(HttpStatusCode.BadRequest, "contribution", ".account-entry-contribution", "Solo una cuenta que sigue su rentabilidad recibe aportes. No se puede retirar más de lo que había. Hasta 2 decimales y 12 cifras.", false)]
    [InlineData(HttpStatusCode.InternalServerError, null, ".general-error", "No se pudo guardar. Inténtalo de nuevo.", false)]
    public void A_refusal_about_what_was_typed_keeps_the_dialog_open_with_the_text(HttpStatusCode status, string? field, string where, string message, bool reloads)
    {
        Api.Raw($"api/wealth/entries/{Second.Id}", status, FakeApi.Problem(field), "PUT");
        var page = Open();

        MenuAction(page, "Acciones: registro del 10/06/2026", "Editar");
        page.WaitForAssertion(() => page.Find(".mud-dialog .account-entry-value input"));
        DialogButton(page, "Guardar");

        page.WaitForAssertion(() => Assert.Contains(message, page.Find($".mud-dialog {where}").TextContent, StringComparison.Ordinal));
        page.WaitForAssertion(() => Assert.Equal(reloads ? 2 : 1, Api.To(Path).Count()));
    }

    [Theory]
    [InlineData("recordedOn")]
    [InlineData("valueBefore")]
    [InlineData("contribution")]
    public void A_refusal_at_a_field_goes_once_that_field_changes(string field)
    {
        Api.Raw($"api/wealth/entries/{Second.Id}", HttpStatusCode.BadRequest, FakeApi.Problem(field), "PUT");
        var page = Open();
        MenuAction(page, "Acciones: registro del 10/06/2026", "Editar");
        page.WaitForAssertion(() => page.Find(".mud-dialog .account-entry-value input"));
        DialogButton(page, "Guardar");
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll(".mud-dialog .mud-input-error")));

        switch (field)
        {
            case "recordedOn":
                page.Find(".mud-dialog .account-entry-date input").Input("11/06/2026");
                break;
            case "valueBefore":
                page.Find(".mud-dialog .account-entry-value input").Input("1030000");
                break;
            default:
                page.Find(".mud-dialog .account-entry-contribution input").Input("400000");
                break;
        }

        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".mud-dialog .mud-input-error")));
    }

    [Theory]
    [InlineData(HttpStatusCode.Conflict, null, "Esta cuenta se archivó: restáurala para cambiar sus registros.")]
    [InlineData(HttpStatusCode.Conflict, "accountId", "Esta cuenta se archivó: restáurala para cambiar sus registros.")]
    [InlineData(HttpStatusCode.NotFound, null, "Ya no existe: la lista se actualizó.")]
    [InlineData(HttpStatusCode.Conflict, "id", "Este registro ya se había guardado, sin tus últimos cambios. Búscalo en la lista para editarlo.")]
    public void A_refusal_because_the_account_or_the_record_changed_closes_the_dialog_and_says_why(HttpStatusCode status, string? field, string message)
    {
        Api.Raw("api/wealth/entries", status, FakeApi.Problem(field), "POST");
        var page = Open();
        page.Find(".account-add-entry").Click();
        page.WaitForAssertion(() => page.Find(".mud-dialog .account-entry-value input"));
        page.Find(".mud-dialog .account-entry-value input").Input("1700000");

        DialogButton(page, "Agregar");

        page.WaitForAssertion(() => Assert.Contains(message, page.Markup, StringComparison.Ordinal));
        Assert.Empty(page.FindAll(".mud-dialog"));
        Assert.Equal(2, Api.To(Path).Count());
    }

    [Fact]
    public void A_refused_delete_says_why()
    {
        Api.Raw($"api/wealth/entries/{Second.Id}", HttpStatusCode.Forbidden, "{}", "DELETE");
        var page = Open();

        MenuAction(page, "Acciones: registro del 10/06/2026", "Eliminar");
        DialogButton(page, "Eliminar");

        page.WaitForAssertion(() => Assert.Contains("Ya no puedes cambiar los registros.", page.Markup, StringComparison.Ordinal));
    }

    [Fact]
    public void While_the_dialog_saves_it_can_t_save_twice()
    {
        var release = Api.Hold($"api/wealth/entries/{Second.Id}", "PUT");
        Api.Respond($"api/wealth/entries/{Second.Id}", HttpStatusCode.NoContent, "PUT");
        var page = Open();
        MenuAction(page, "Acciones: registro del 10/06/2026", "Editar");
        page.WaitForAssertion(() => page.Find(".mud-dialog .account-entry-value input"));

        DialogButton(page, "Guardar");
        page.WaitForAssertion(() => Assert.True(DialogButtonElement(page, "Guardar").HasAttribute("disabled")));
        release.SetResult();

        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".mud-dialog")));
        Assert.Single(Api.To($"api/wealth/entries/{Second.Id}", "PUT"));
    }

    // ---- Helpers

    private static string Text(IRenderedComponent<Routes> page, string selector) => Clean(page.Find(selector).TextContent);

    private static IEnumerable<string> Rows(IRenderedComponent<Routes> page) =>
        page.FindAll(".account-records-table tr").Select(r => Clean(string.Join(" ", r.Children.Select(c => c.TextContent))));

    private IRenderedComponent<Routes> Navigate()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/wealth/accounts/{Id}");
        return Render<Routes>();
    }

    private IRenderedComponent<Routes> Open()
    {
        var page = Navigate();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll(".account-hero")));
        return page;
    }
}
