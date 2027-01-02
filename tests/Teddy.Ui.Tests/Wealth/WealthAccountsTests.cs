using System.Net;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Teddy.Contracts.Auth;
using Teddy.Contracts.Wealth;
using Teddy.Domain.Accounts;
using Teddy.Domain.Members;
using Teddy.Ui.Shell;
using Teddy.Ui.Wealth;

namespace Teddy.Ui.Tests.Wealth;

/// <summary>An admin's accounts on «Patrimonio» (D35, #179): adding, editing, archiving and restoring. Names and amounts are made up (D12).</summary>
public class WealthAccountsTests : UiTestContext
{
    private static readonly MeResponse AdminMe = Member with { Role = MemberRole.Admin, DisplayName = "Admin" };
    private static readonly Guid Luis = Guid.CreateVersion7();
    private static readonly Guid Beto = Guid.CreateVersion7(); // no longer active
    private static readonly ReturnsResponse NoReturns = new(0m, 0m, 0m, null, null, null, null, null, null);

    private static readonly AccountResponse Savings = Account("Cuenta de ahorros", AccountKind.Bank, 9_200_000m, owner: Beto);
    private static readonly AccountResponse Conservative = Account("Conservador", AccountKind.Investment, 14_100_000m, "Fondora", Luis) with { FollowsReturn = true, FixedMonthlyContribution = 700_000m };
    private static readonly AccountResponse Moderate = Account("Moderado", AccountKind.Investment, 21_700_000m, "Fondora");
    private static readonly AccountResponse Old = Account("Vieja", AccountKind.Savings, 0m, "Fiducia") with { Archived = true };

    private static AccountResponse Account(string name, AccountKind kind, decimal value, string? institution = null, Guid? owner = null) =>
        new(Guid.CreateVersion7(), name, kind, institution, owner, false, null, false, new DateOnly(2026, 12, 1), value, null, value);

    private static WealthResponse Wealth(params AccountResponse[] accounts) =>
        new(accounts.Sum(a => a.Value), accounts, NoReturns, [], [new NetWorthMonthResponse(new DateOnly(2026, 12, 1), accounts.Sum(a => a.Value))], []);

    public WealthAccountsTests()
    {
        Api.Answer("api/me", AdminMe);
        Api.Answer("api/members/names", new List<FamilyMemberResponse>
        {
            new(Member.MemberId, "Ana", true, "#7FB2FF"), new(Luis, "Luis", true, "#F5C451"), new(Beto, "Beto", false, "#A6EBAE"),
        });
        Api.Answer("api/wealth", Wealth(Savings, Conservative, Moderate, Old));
    }

    // ---- Who sees what

    [Fact]
    public void A_member_sees_no_account_actions_nor_the_archived_ones()
    {
        Api.Answer("api/me", Member);

        var page = Open();

        Assert.Empty(page.FindAll(".wealth-add-account"));
        Assert.Empty(page.FindAll(".account-menu, .wealth-actions"));
        Assert.Empty(page.FindAll(".wealth-show-archived"));
    }

    [Fact]
    public void An_admin_has_an_actions_menu_on_each_account_but_not_on_a_provider_s_line()
    {
        var page = Open();

        Assert.Equal("Nueva cuenta", Clean(page.Find(".wealth-add-account").TextContent));
        Assert.Equal("Acciones", Clean(page.FindAll(".wealth-table thead .wealth-actions")[0].TextContent));
        Assert.NotNull(page.Find($"button[aria-label='{MenuLabel("Cuenta de ahorros")}']"));
        Assert.Empty(page.Find(".wealth-group").QuerySelectorAll(".account-menu")); // Fondora's line
        page.Find(".wealth-group-toggle").Click();
        Assert.Equal(2, page.FindAll(".wealth-account .account-menu").Count);
        OpenMenu(page, MenuLabel("Conservador"));
        page.WaitForAssertion(() => Assert.Equal(["Editar", "Archivar", "Cancelar"], page.FindAll(".mud-menu-item").Select(i => i.TextContent.Trim())));
    }

    [Theory]
    [InlineData(false, false, "Aún no hay cuentas en Patrimonio. Quien administra el presupuesto las agrega.")]
    [InlineData(true, false, "Aún no hay cuentas en Patrimonio. Agrega la primera con «Nueva cuenta».")]
    [InlineData(true, true, "No hay cuentas activas. Agrega una con «Nueva cuenta», o restaura una con «Mostrar archivadas».")]
    public void With_no_active_account_it_says_what_can_be_done(bool admin, bool archived, string text)
    {
        Api.Answer("api/me", admin ? AdminMe : Member);
        Api.Answer("api/wealth", archived ? Wealth(Old) : Wealth());

        var page = Open();

        Assert.Equal(text, Clean(page.Find(".empty").TextContent));
        Assert.Equal(archived ? 1 : 0, page.FindAll(".wealth-show-archived").Count);
    }

    // ---- Adding and editing

    [Fact]
    public void An_admin_adds_an_account_with_every_setting()
    {
        Api.Answer("api/wealth/accounts", Moderate, "POST", HttpStatusCode.Created);
        var page = Open();

        page.Find(".wealth-add-account").Click();
        Name(page, "Fondo de retiro");
        Choose(page, "account-kind", "Pensión");
        Institution(page, "Fiducia");
        Choose(page, "account-owner", "Luis");
        page.Find(".mud-dialog .account-follows input").Change(true);
        page.Find(".mud-dialog .account-fixed input").Input("700000");
        DialogButton(page, "Agregar");

        page.WaitForAssertion(() => Assert.Single(Api.To("api/wealth/accounts", "POST")));
        Assert.Equal(new AccountRequest("Fondo de retiro", AccountKind.Pension, "Fiducia", Luis, true, 700_000m), Api.Body<AccountRequest>(Api.To("api/wealth/accounts", "POST").Single()));
        page.WaitForAssertion(() => Assert.Equal(2, Api.To("api/wealth").Count())); // reloaded
    }

    [Fact]
    public void A_new_account_starts_as_the_family_s_bank_account_with_nothing_else()
    {
        Api.Answer("api/wealth/accounts", Moderate, "POST", HttpStatusCode.Created);
        var page = Open();

        page.Find(".wealth-add-account").Click();
        Name(page, "Efectivo");
        Assert.Equal("Cuenta bancaria", page.Find(".mud-dialog .account-kind input").GetAttribute("value"));
        Assert.Equal("Familia", page.Find(".mud-dialog .account-owner input").GetAttribute("value"));
        DialogButton(page, "Agregar");

        page.WaitForAssertion(() => Assert.Single(Api.To("api/wealth/accounts", "POST")));
        Assert.Equal(new AccountRequest("Efectivo", AccountKind.Bank), Api.Body<AccountRequest>(Api.To("api/wealth/accounts", "POST").Single()));
    }

    [Fact]
    public void The_owners_offered_are_the_family_and_the_active_members()
    {
        var page = Open();

        page.Find(".wealth-add-account").Click();
        page.WaitForAssertion(() => page.Find(".mud-dialog .account-owner").MouseDown());

        page.WaitForAssertion(() => Assert.Equal(["Familia", "Ana", "Luis"], page.FindAll(".mud-list-item").Select(i => i.TextContent.Trim())));
    }

    [Fact]
    public void The_institutions_in_use_are_suggested_archived_ones_too_each_once()
    {
        Api.Answer("api/wealth", Wealth(Savings, Conservative, Moderate with { Institution = "FONDORA" }, Old));
        var page = Open();
        page.Find(".wealth-add-account").Click();
        page.WaitForAssertion(() => page.Find(".mud-dialog .account-institution input"));

        page.Find(".mud-dialog .account-institution .mud-input-adornment button").Click(); // the arrow opens the whole list
        Clock.Advance(TimeSpan.FromSeconds(1));
        page.WaitForAssertion(() => Assert.Equal(["Fiducia", "Fondora"], Suggested(page)));
        Institution(page, "fon");
        page.WaitForAssertion(() => Assert.Equal(["Fondora"], Suggested(page)));
        page.FindAll(".mud-popover-open .mud-list-item").Single().Click();

        page.WaitForAssertion(() => Assert.Equal("Fondora", page.Find(".mud-dialog .account-institution input").GetAttribute("value")));
    }

    [Theory]
    [InlineData("Deuda")]
    [InlineData("Tarjeta de crédito")]
    public void A_debt_or_a_card_has_no_return_to_follow_nor_a_fixed_contribution(string kind)
    {
        Api.Answer("api/wealth/accounts", Moderate, "POST", HttpStatusCode.Created);
        var page = Open();
        page.Find(".wealth-add-account").Click();
        Name(page, "Préstamo");
        page.Find(".mud-dialog .account-follows input").Change(true);
        page.Find(".mud-dialog .account-fixed input").Input("500000");

        Choose(page, "account-kind", kind);

        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".mud-dialog .account-follows, .mud-dialog .account-fixed")));
        DialogButton(page, "Agregar");
        page.WaitForAssertion(() => Assert.Single(Api.To("api/wealth/accounts", "POST")));
        var sent = Api.Body<AccountRequest>(Api.To("api/wealth/accounts", "POST").Single());
        Assert.False(sent.FollowsReturn);
        Assert.Null(sent.FixedMonthlyContribution);
    }

    [Fact]
    public void Editing_starts_from_the_account_s_settings_and_sends_every_one()
    {
        Api.Respond($"api/wealth/accounts/{Conservative.Id}", HttpStatusCode.NoContent, "PUT");
        var page = Open();
        page.Find(".wealth-group-toggle").Click();

        MenuAction(page, MenuLabel("Conservador"), "Editar");
        page.WaitForAssertion(() => Assert.Equal("Conservador", page.Find(".mud-dialog .account-name input").GetAttribute("value")));
        Assert.Equal("Editar «Conservador»", Clean(page.Find(".mud-dialog .mud-dialog-title").TextContent));
        Assert.Equal("Inversión", page.Find(".mud-dialog .account-kind input").GetAttribute("value"));
        Assert.Equal("Fondora", page.Find(".mud-dialog .account-institution input").GetAttribute("value"));
        Assert.Equal("Luis", page.Find(".mud-dialog .account-owner input").GetAttribute("value"));
        Assert.Equal("700.000", page.Find(".mud-dialog .account-fixed input").GetAttribute("value"));
        Institution(page, "");
        DialogButton(page, "Guardar");

        page.WaitForAssertion(() => Assert.Single(Api.To($"api/wealth/accounts/{Conservative.Id}", "PUT")));
        Assert.Equal(new AccountRequest("Conservador", AccountKind.Investment, null, Luis, true, 700_000m), Api.Body<AccountRequest>(Api.To($"api/wealth/accounts/{Conservative.Id}", "PUT").Single()));
    }

    [Fact]
    public void The_family_s_account_is_edited_as_the_family_s()
    {
        Api.Respond($"api/wealth/accounts/{Moderate.Id}", HttpStatusCode.NoContent, "PUT");
        var page = Open();
        page.Find(".wealth-group-toggle").Click();

        MenuAction(page, MenuLabel("Moderado"), "Editar");
        page.WaitForAssertion(() => Assert.Equal("Familia", page.Find(".mud-dialog .account-owner input").GetAttribute("value")));
        DialogButton(page, "Guardar");

        page.WaitForAssertion(() => Assert.Single(Api.To($"api/wealth/accounts/{Moderate.Id}", "PUT")));
        Assert.Equal(new AccountRequest("Moderado", AccountKind.Investment, "Fondora"), Api.Body<AccountRequest>(Api.To($"api/wealth/accounts/{Moderate.Id}", "PUT").Single()));
    }

    [Fact]
    public void An_owner_no_longer_active_is_still_offered_for_their_account_and_kept()
    {
        Api.Respond($"api/wealth/accounts/{Savings.Id}", HttpStatusCode.NoContent, "PUT");
        var page = Open();

        MenuAction(page, MenuLabel("Cuenta de ahorros"), "Editar");
        page.WaitForAssertion(() => Assert.Equal("Beto", page.Find(".mud-dialog .account-owner input").GetAttribute("value")));
        page.Find(".mud-dialog .account-owner").MouseDown();
        page.WaitForAssertion(() => Assert.Equal(["Familia", "Ana", "Luis", "Beto"], page.FindAll(".mud-list-item").Select(i => i.TextContent.Trim())));
        page.FindAll(".mud-list-item").Single(i => i.TextContent.Trim() == "Beto").Click();
        DialogButton(page, "Guardar");

        page.WaitForAssertion(() => Assert.Single(Api.To($"api/wealth/accounts/{Savings.Id}", "PUT")));
        Assert.Equal(Beto, Api.Body<AccountRequest>(Api.To($"api/wealth/accounts/{Savings.Id}", "PUT").Single()).OwnerMemberId);
    }

    [Fact]
    public void Without_the_members_names_an_account_s_owner_reads_a_dash_and_is_kept()
    {
        Api.Respond("api/members/names", HttpStatusCode.InternalServerError);
        Api.Respond($"api/wealth/accounts/{Conservative.Id}", HttpStatusCode.NoContent, "PUT");
        var page = Open();
        page.Find(".wealth-group-toggle").Click();

        MenuAction(page, MenuLabel("Conservador"), "Editar");
        page.WaitForAssertion(() => Assert.Equal("—", page.Find(".mud-dialog .account-owner input").GetAttribute("value")));
        DialogButton(page, "Guardar");

        page.WaitForAssertion(() => Assert.Single(Api.To($"api/wealth/accounts/{Conservative.Id}", "PUT")));
        Assert.Equal(Luis, Api.Body<AccountRequest>(Api.To($"api/wealth/accounts/{Conservative.Id}", "PUT").Single()).OwnerMemberId);
    }

    [Fact]
    public void While_the_dialog_saves_it_can_t_save_twice()
    {
        var release = Api.Hold($"api/wealth/accounts/{Savings.Id}", "PUT");
        Api.Respond($"api/wealth/accounts/{Savings.Id}", HttpStatusCode.NoContent, "PUT");
        var page = Open();
        MenuAction(page, MenuLabel("Cuenta de ahorros"), "Editar");
        Name(page, "Ahorros");

        DialogButton(page, "Guardar");
        page.WaitForAssertion(() => Assert.True(DialogButtonElement(page, "Guardar").HasAttribute("disabled")));
        Assert.True(DialogButtonElement(page, "Cancelar").HasAttribute("disabled"));
        release.SetResult();

        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".mud-dialog")));
        Assert.Single(Api.To($"api/wealth/accounts/{Savings.Id}", "PUT"));
    }

    [Fact]
    public void An_empty_name_is_pointed_out_once_agregar_is_tried_and_cancelling_sends_nothing()
    {
        var page = Open();
        page.Find(".wealth-add-account").Click();
        page.WaitForAssertion(() => page.Find(".mud-dialog"));
        Assert.DoesNotContain("Escribe un nombre.", page.Find(".mud-dialog").TextContent, StringComparison.Ordinal);

        DialogButton(page, "Agregar");

        page.WaitForAssertion(() => Assert.Contains("Escribe un nombre.", page.Find(".mud-dialog .account-name").TextContent, StringComparison.Ordinal));
        Name(page, "Efectivo");
        page.WaitForAssertion(() => Assert.DoesNotContain("Escribe un nombre.", page.Find(".mud-dialog .account-name").TextContent, StringComparison.Ordinal));
        DialogButton(page, "Cancelar");
        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".mud-dialog")));
        Assert.Empty(Api.To("api/wealth/accounts", "POST"));
    }

    [Theory]
    [InlineData("0", AccountDialog.FixedRule)]
    [InlineData("1000000000000", "Hasta 2 decimales y 12 cifras.")]
    public void A_fixed_contribution_that_can_t_be_one_says_why_and_can_t_be_saved(string typed, string message)
    {
        var page = Open();
        page.Find(".wealth-add-account").Click();
        Name(page, "Fondo");

        page.Find(".mud-dialog .account-fixed input").Input(typed);

        page.WaitForAssertion(() => Assert.Contains(message, page.Find(".mud-dialog .account-fixed").TextContent, StringComparison.Ordinal));
        Assert.True(DialogButtonElement(page, "Agregar").HasAttribute("disabled"));
        page.Find(".mud-dialog .account-fixed input").Input("");
        page.WaitForAssertion(() => Assert.False(DialogButtonElement(page, "Agregar").HasAttribute("disabled")));
    }

    [Fact]
    public void A_fixed_contribution_that_can_t_be_one_goes_with_its_field()
    {
        var page = Open();
        page.Find(".wealth-add-account").Click();
        Name(page, "Fondo");
        page.Find(".mud-dialog .account-fixed input").Input("3-5"); // a sum's result below 0 (#224)

        Choose(page, "account-kind", "Deuda");
        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".mud-dialog .account-fixed")));
        Choose(page, "account-kind", "Inversión");

        page.WaitForAssertion(() => Assert.Equal("", page.Find(".mud-dialog .account-fixed input").GetAttribute("value") ?? ""));
        Assert.False(DialogButtonElement(page, "Agregar").HasAttribute("disabled"));
    }

    // ---- When a change is refused

    [Theory]
    [InlineData(HttpStatusCode.Conflict, "name", ".account-name", "Ya hay una cuenta activa con ese nombre y la misma institución (o ninguna).", true)]
    [InlineData(HttpStatusCode.BadRequest, "name", ".account-name", "El nombre debe tener entre 1 y 100 caracteres, sin caracteres invisibles.", false)]
    [InlineData(HttpStatusCode.BadRequest, "institution", ".account-institution", "La institución tiene hasta 100 caracteres, sin caracteres invisibles.", false)]
    [InlineData(HttpStatusCode.Conflict, "ownerMemberId", ".account-owner", "Esa persona ya no está activa: elige otra, o Familia.", true)]
    [InlineData(HttpStatusCode.BadRequest, "fixedMonthlyContribution", ".account-fixed", AccountDialog.FixedRule, false)]
    [InlineData(HttpStatusCode.InternalServerError, null, ".general-error", "No se pudo guardar. Inténtalo de nuevo.", false)]
    public void A_refusal_about_what_was_typed_keeps_the_dialog_open_with_the_text(
        HttpStatusCode status, string? field, string where, string message, bool reloads)
    {
        Api.Raw($"api/wealth/accounts/{Savings.Id}", status, FakeApi.Problem(field), "PUT");
        var page = Open();

        MenuAction(page, MenuLabel("Cuenta de ahorros"), "Editar");
        Name(page, "Ahorros");
        DialogButton(page, "Guardar");

        page.WaitForAssertion(() => Assert.Contains(message, page.Find($".mud-dialog {where}").TextContent, StringComparison.Ordinal));
        Assert.Equal("Ahorros", page.Find(".mud-dialog .account-name input").GetAttribute("value")); // what was typed is kept
        page.WaitForAssertion(() => Assert.Equal(reloads ? 2 : 1, Api.To("api/wealth").Count())); // a clash: the page behind may be old
    }

    [Theory]
    [InlineData("name", "name")]
    [InlineData("name", "institution")] // a name is taken at an institution: another institution frees it
    [InlineData("institution", "institution")]
    [InlineData("ownerMemberId", "ownerMemberId")]
    [InlineData("fixedMonthlyContribution", "fixedMonthlyContribution")]
    public void A_refusal_at_a_field_goes_once_that_field_changes(string field, string changed)
    {
        Api.Raw($"api/wealth/accounts/{Conservative.Id}", field is "name" or "ownerMemberId" ? HttpStatusCode.Conflict : HttpStatusCode.BadRequest, FakeApi.Problem(field), "PUT");
        var page = Open();
        page.Find(".wealth-group-toggle").Click();
        MenuAction(page, MenuLabel("Conservador"), "Editar");
        page.WaitForAssertion(() => page.Find(".mud-dialog .account-name input"));
        DialogButton(page, "Guardar");
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll(".mud-dialog .mud-input-error")));

        switch (changed)
        {
            case "name":
                Name(page, "Conservador 2");
                break;
            case "institution":
                Institution(page, "Fiducia");
                break;
            case "ownerMemberId":
                Choose(page, "account-owner", "Familia");
                break;
            default:
                page.Find(".mud-dialog .account-fixed input").Input("800000");
                break;
        }

        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".mud-dialog .mud-input-error")));
    }

    [Theory]
    [InlineData(HttpStatusCode.Conflict, "La lista cambió mientras tanto y se actualizó. Revísala y vuelve a intentarlo.", true)]
    [InlineData(HttpStatusCode.Forbidden, "Ya no puedes cambiar las cuentas: tu rol cambió.", false)]
    public void A_refusal_because_the_accounts_or_the_role_changed_closes_the_dialog_and_says_why(HttpStatusCode status, string message, bool reloads)
    {
        Api.Raw($"api/wealth/accounts/{Savings.Id}", status, FakeApi.Problem(null), "PUT");
        var page = Open();

        MenuAction(page, MenuLabel("Cuenta de ahorros"), "Editar");
        Name(page, "Ahorros");
        DialogButton(page, "Guardar");

        page.WaitForAssertion(() => Assert.Contains(message, page.Markup, StringComparison.Ordinal));
        Assert.Empty(page.FindAll(".mud-dialog"));
        Assert.Equal(reloads ? 2 : 1, Api.To("api/wealth").Count());
    }

    // ---- Archiving and restoring

    [Fact]
    public void Archiving_asks_first_and_says_what_it_means()
    {
        Api.Respond($"api/wealth/accounts/{Savings.Id}/archive", HttpStatusCode.NoContent, "POST");
        var page = Open();

        MenuAction(page, MenuLabel("Cuenta de ahorros"), "Archivar");
        page.WaitForAssertion(() => Assert.Contains("Solo se archiva una cuenta cuyo último valor es 0.", page.Find(".mud-dialog").TextContent, StringComparison.Ordinal));
        Assert.Contains("¿Archivar «Cuenta de ahorros»?", page.Find(".mud-dialog").TextContent, StringComparison.Ordinal);
        DialogButton(page, "Archivar");

        page.WaitForAssertion(() => Assert.Single(Api.To($"api/wealth/accounts/{Savings.Id}/archive", "POST")));
        page.WaitForAssertion(() => Assert.Equal(2, Api.To("api/wealth").Count()));
    }

    [Fact]
    public void Cancelling_an_archive_sends_nothing()
    {
        var page = Open();

        MenuAction(page, MenuLabel("Cuenta de ahorros"), "Archivar");
        DialogButton(page, "Cancelar");

        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".mud-dialog")));
        Assert.Empty(Api.To($"api/wealth/accounts/{Savings.Id}/archive", "POST"));
    }

    [Fact]
    public void An_account_still_holding_a_value_isn_t_archived_and_it_says_why()
    {
        Api.Raw($"api/wealth/accounts/{Savings.Id}/archive", HttpStatusCode.Conflict, FakeApi.Problem(null), "POST");
        var page = Open();

        MenuAction(page, MenuLabel("Cuenta de ahorros"), "Archivar");
        DialogButton(page, "Archivar");

        page.WaitForAssertion(() => Assert.Contains("Solo se archiva una cuenta cuyo último valor es 0: anota primero su valor final.", page.Markup, StringComparison.Ordinal));
    }

    [Fact]
    public void Archived_accounts_show_on_request_and_can_be_restored()
    {
        Api.Respond($"api/wealth/accounts/{Old.Id}/restore", HttpStatusCode.NoContent, "POST");
        var page = Open();
        Assert.Empty(page.FindAll(".wealth-archived"));

        page.Find(".wealth-show-archived input").Change(true);

        var row = page.Find(".wealth-archived-row");
        Assert.Equal("Vieja Ahorro o fondo · Fiducia Archivado", Clean(row.TextContent));
        Assert.DoesNotContain("Vieja", page.Find(".wealth-sections").TextContent, StringComparison.Ordinal); // not among the active ones
        OpenMenu(page, MenuLabel("Vieja"));
        page.WaitForAssertion(() => Assert.Equal(["Restaurar", "Cancelar"], page.FindAll(".mud-menu-item").Select(i => i.TextContent.Trim())));
        MenuItem(page, "Restaurar").Click();
        page.WaitForAssertion(() => Assert.Single(Api.To($"api/wealth/accounts/{Old.Id}/restore", "POST")));
        page.Find(".wealth-show-archived input").Change(false);
        Assert.Empty(page.FindAll(".wealth-archived"));
    }

    [Fact]
    public void A_provider_stays_open_when_its_card_moves_to_the_other_column()
    {
        Api.Respond($"api/wealth/accounts/{Old.Id}/restore", HttpStatusCode.NoContent, "POST");
        var page = Open();
        page.Find(".wealth-group-toggle").Click(); // Fondora
        Assert.NotEmpty(page.FindAll(".wealth-column")[1].QuerySelectorAll(".wealth-account"));
        page.Find(".wealth-show-archived input").Change(true);
        Api.Answer("api/wealth", Wealth(Savings, Conservative, Moderate, Old with { Archived = false })); // «Ahorro y fondos» comes before it

        MenuAction(page, MenuLabel("Vieja"), "Restaurar");

        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll(".wealth-column")[0].QuerySelectorAll(".wealth-account")));
    }

    [Fact]
    public void The_archived_accounts_stay_shown_while_inversiones_is_looked_at()
    {
        var page = Open();
        page.Find(".wealth-show-archived input").Change(true);

        page.Find("#wealth-tab-investments").Click();
        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".wealth-show-archived")));
        page.Find("#wealth-tab-summary").Click();

        page.WaitForAssertion(() => Assert.NotNull(page.Find(".wealth-archived")));
    }

    [Fact]
    public void Once_the_last_archived_account_is_restored_the_next_one_archived_isn_t_shown_unasked()
    {
        Api.Respond($"api/wealth/accounts/{Old.Id}/restore", HttpStatusCode.NoContent, "POST");
        var page = Open();
        page.Find(".wealth-show-archived input").Change(true);
        Api.Answer("api/wealth", Wealth(Savings, Conservative, Moderate, Old with { Archived = false }));

        MenuAction(page, MenuLabel("Vieja"), "Restaurar");
        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".wealth-show-archived")));
        Api.Answer("api/wealth", Wealth(Savings with { Archived = true }, Conservative, Moderate, Old with { Archived = false }));
        page.Find("button[aria-label='Actualizar']").Click();

        page.WaitForAssertion(() => Assert.Single(page.FindAll(".wealth-show-archived")));
        Assert.Empty(page.FindAll(".wealth-archived"));
    }

    [Fact]
    public void An_archived_account_without_an_institution_shows_its_kind_alone()
    {
        Api.Answer("api/wealth", Wealth(Savings, Old with { Institution = null }));
        var page = Open();

        page.Find(".wealth-show-archived input").Change(true);

        Assert.Equal("Vieja Ahorro o fondo Archivado", Clean(page.Find(".wealth-archived-row").TextContent));
    }

    [Fact]
    public void A_restore_whose_name_is_taken_says_so()
    {
        Api.Raw($"api/wealth/accounts/{Old.Id}/restore", HttpStatusCode.Conflict, FakeApi.Problem(null), "POST");
        var page = Open();
        page.Find(".wealth-show-archived input").Change(true);

        MenuAction(page, MenuLabel("Vieja"), "Restaurar");

        page.WaitForAssertion(() => Assert.Contains("Ya hay una cuenta activa con ese nombre y la misma institución (o ninguna): cambia el nombre de una de las dos.", page.Markup, StringComparison.Ordinal));
    }

    [Fact]
    public void Buttons_and_menus_wait_while_a_change_is_sent()
    {
        var release = Api.Hold($"api/wealth/accounts/{Savings.Id}/archive", "POST");
        Api.Respond($"api/wealth/accounts/{Savings.Id}/archive", HttpStatusCode.NoContent, "POST");
        var page = Open();

        MenuAction(page, MenuLabel("Cuenta de ahorros"), "Archivar");
        DialogButton(page, "Archivar");

        page.WaitForAssertion(() => Assert.True(page.Find(".wealth-add-account").HasAttribute("disabled")));
        Assert.True(page.Find("button[aria-label='Actualizar']").HasAttribute("disabled"));
        Assert.True(page.Find($"button[aria-label='{MenuLabel("Cuenta de ahorros")}']").HasAttribute("disabled"));
        release.SetResult();
        page.WaitForAssertion(() => Assert.False(page.Find(".wealth-add-account").HasAttribute("disabled")));
    }

    // ---- Helpers

    private static string MenuLabel(string account) => $"Acciones de «{account}»";

    private static void Name(IRenderedComponent<Routes> page, string name)
    {
        page.WaitForAssertion(() => page.Find(".mud-dialog .account-name input"));
        page.Find(".mud-dialog .account-name input").Input(name);
    }

    private void Institution(IRenderedComponent<Routes> page, string typed)
    {
        page.WaitForAssertion(() => page.Find(".mud-dialog .account-institution input"));
        page.Find(".mud-dialog .account-institution input").Input(typed);
        Clock.Advance(TimeSpan.FromSeconds(1));
    }

    private static List<string> Suggested(IRenderedComponent<Routes> page) =>
        [.. page.FindAll(".mud-popover-open .mud-list-item").Select(i => i.TextContent.Trim())];

    private IRenderedComponent<Routes> Open()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("/wealth");
        var page = Render<Routes>();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll(".wealth-hero, .empty")));
        return page;
    }
}
