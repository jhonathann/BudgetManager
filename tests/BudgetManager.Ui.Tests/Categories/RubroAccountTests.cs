using System.Net;
using BudgetManager.Contracts.Auth;
using BudgetManager.Contracts.Categories;
using BudgetManager.Contracts.Wealth;
using BudgetManager.Domain.Accounts;
using BudgetManager.Domain.Categories;
using BudgetManager.Domain.Members;
using BudgetManager.Ui.Shell;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace BudgetManager.Ui.Tests.Categories;

/// <summary>A savings rubro feeds an account (D35, #181), set in the rubro's dialog. Names are made up (D12).</summary>
public class RubroAccountTests : UiTestContext
{
    private static readonly MeResponse AdminMe = Member with { Role = MemberRole.Admin, DisplayName = "Admin" };
    private static readonly Guid FoodId = Guid.CreateVersion7();
    private static readonly Guid MarketId = Guid.CreateVersion7();
    private static readonly Guid FruitId = Guid.CreateVersion7();
    private static readonly Guid SavingsId = Guid.CreateVersion7();
    private static readonly Guid FundsId = Guid.CreateVersion7();
    private static readonly Guid MonthlyId = Guid.CreateVersion7();

    private static readonly AccountResponse Fund = Account("Conservador", followed: true);
    private static readonly AccountResponse Pension = Account("Pensión", followed: true);
    private static readonly AccountResponse Bank = Account("Banco", followed: false);
    private static readonly AccountResponse Closed = Account("Cerrado", followed: true) with { Archived = true };

    private static AccountResponse Account(string name, bool followed) =>
        new(Guid.CreateVersion7(), name, AccountKind.Investment, null, null, followed, null, false, null, 0m, null, null);

    private static List<CategoryResponse> Tree(Guid? feeds = null) =>
    [
        new(FoodId, "Comida", 0m, null, [new(MarketId, FoodId, "Mercado", null, [new(FruitId, MarketId, "Frutas", null)])], "#5BD46A", CategoryKind.Spending),
        new(SavingsId, "Ahorro", 0m, null, [new(FundsId, SavingsId, "Fondos", null, [new(MonthlyId, FundsId, "Aporte mensual", null, feeds)])], "#A6EBAE", CategoryKind.Savings),
    ];

    public RubroAccountTests()
    {
        Api.Answer("api/me", AdminMe);
        Api.Answer("api/categories", Tree());
        Feedable(MonthlyId, Fund, Pension);
        Feedable(FruitId, Fund, Pension);
        Api.Respond($"api/rubros/{MonthlyId}", HttpStatusCode.NoContent, "PUT");
        Api.Respond($"api/rubros/{FruitId}", HttpStatusCode.NoContent, "PUT");
    }

    [Fact]
    public void A_savings_rubro_can_feed_an_active_followed_account()
    {
        var page = Open();

        Edit(page, "Ahorro", "Aporte mensual");
        page.WaitForAssertion(() => Assert.Equal("Ninguna", page.Find(".mud-dialog .tree-item-account input").GetAttribute("value")));
        page.Find(".mud-dialog .tree-item-account").MouseDown();
        page.WaitForAssertion(() => Assert.Equal(["Ninguna", "Conservador", "Pensión"], page.FindAll(".mud-list-item").Select(i => i.TextContent.Trim())));
        page.FindAll(".mud-list-item").Single(i => i.TextContent.Trim() == "Pensión").Click();
        DialogButton(page, "Guardar");

        page.WaitForAssertion(() => Assert.Single(Api.To($"api/rubros/{MonthlyId}", "PUT")));
        Assert.Equal(new EditRubroRequest("Aporte mensual", FundsId, Pension.Id), Api.Body<EditRubroRequest>(Api.To($"api/rubros/{MonthlyId}", "PUT").Single()));
    }

    [Fact]
    public void The_account_it_feeds_shows_even_when_no_longer_followed_and_a_rename_keeps_it()
    {
        var unfollowed = Bank;
        Api.Answer("api/categories", Tree(feeds: unfollowed.Id));
        Feedable(MonthlyId, unfollowed.Id, Bank, Fund, Pension); // the one it feeds, whatever it is now
        var page = Open();

        Edit(page, "Ahorro", "Aporte mensual");
        page.WaitForAssertion(() => Assert.Equal("Banco", page.Find(".mud-dialog .tree-item-account input").GetAttribute("value")));
        page.Find(".mud-dialog .tree-item-name input").Input("Aporte");
        DialogButton(page, "Guardar");

        page.WaitForAssertion(() => Assert.Single(Api.To($"api/rubros/{MonthlyId}", "PUT")));
        Assert.Equal(unfollowed.Id, Api.Body<EditRubroRequest>(Api.To($"api/rubros/{MonthlyId}", "PUT").Single()).FedAccountId);
    }

    [Fact]
    public void The_link_shown_is_the_server_s_not_the_page_s()
    {
        Api.Answer("api/categories", Tree(feeds: Closed.Id)); // the page's, stale: changed on another device meanwhile
        Feedable(MonthlyId, Pension.Id, Fund, Pension);
        var page = Open();

        Edit(page, "Ahorro", "Aporte mensual");

        page.WaitForAssertion(() => Assert.Equal("Pensión", page.Find(".mud-dialog .tree-item-account input").GetAttribute("value")));
    }

    [Fact]
    public void Another_rubro_has_no_account_and_one_moved_out_of_savings_feeds_none()
    {
        Api.Answer("api/categories", Tree(feeds: Fund.Id));
        Feedable(MonthlyId, Fund.Id, Fund, Pension);
        var page = Open();

        Edit(page, "Comida", "Frutas");
        page.WaitForAssertion(() => page.Find(".mud-dialog .tree-item-name input"));
        Assert.Empty(page.FindAll(".mud-dialog .tree-item-account"));
        DialogButton(page, "Cancelar");
        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".mud-dialog")));

        Edit(page, "Ahorro", "Aporte mensual");
        page.WaitForAssertion(() => page.Find(".mud-dialog .tree-item-account"));
        Choose(page, "tree-item-parent", "Comida › Mercado");
        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".mud-dialog .tree-item-account")));
        DialogButton(page, "Guardar");

        page.WaitForAssertion(() => Assert.Single(Api.To($"api/rubros/{MonthlyId}", "PUT")));
        Assert.Equal(new EditRubroRequest("Aporte mensual", MarketId, null), Api.Body<EditRubroRequest>(Api.To($"api/rubros/{MonthlyId}", "PUT").Single()));
    }

    [Fact]
    public void A_rubro_moved_into_savings_can_then_feed_an_account()
    {
        var page = Open();

        Edit(page, "Comida", "Frutas");
        Choose(page, "tree-item-parent", "Ahorro › Fondos");

        page.WaitForAssertion(() => Assert.Equal("Ninguna", page.Find(".mud-dialog .tree-item-account input").GetAttribute("value")));
    }

    [Fact]
    public void Without_the_accounts_the_field_doesn_t_show_and_the_link_is_sent_as_it_is()
    {
        Api.Answer("api/categories", Tree(feeds: Fund.Id));
        Api.Respond($"api/rubros/{MonthlyId}/accounts", HttpStatusCode.InternalServerError);
        var page = Open();

        Edit(page, "Ahorro", "Aporte mensual");
        page.WaitForAssertion(() => page.Find(".mud-dialog .tree-item-name input"));
        Assert.Empty(page.FindAll(".mud-dialog .tree-item-account"));
        DialogButton(page, "Guardar");

        page.WaitForAssertion(() => Assert.Single(Api.To($"api/rubros/{MonthlyId}", "PUT")));
        Assert.Equal(Fund.Id, Api.Body<EditRubroRequest>(Api.To($"api/rubros/{MonthlyId}", "PUT").Single()).FedAccountId);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, "Solo un rubro de una categoría de ahorro alimenta una cuenta.", false)]
    [InlineData(HttpStatusCode.Conflict, "Esa cuenta ya no está activa o ya no sigue su rentabilidad: elige otra, o ninguna.", true)]
    public void A_refused_account_shows_at_its_field_until_it_changes(HttpStatusCode status, string message, bool reloads)
    {
        Api.Raw($"api/rubros/{MonthlyId}", status, FakeApi.Problem("fedAccountId"), "PUT");
        var page = Open();
        Edit(page, "Ahorro", "Aporte mensual");
        page.WaitForAssertion(() => page.Find(".mud-dialog .tree-item-account"));
        Choose(page, "tree-item-account", "Pensión"); // one the server could refuse

        DialogButton(page, "Guardar");

        page.WaitForAssertion(() => Assert.Contains(message, page.Find(".mud-dialog .tree-item-account").TextContent, StringComparison.Ordinal));
        Assert.Equal(reloads ? 2 : 1, Api.To("api/categories").Count());
        Choose(page, "tree-item-account", "Conservador");
        page.WaitForAssertion(() => Assert.DoesNotContain(message, page.Find(".mud-dialog .tree-item-account").TextContent, StringComparison.Ordinal));
    }

    [Fact]
    public void Without_the_accounts_a_rubro_moved_out_of_savings_feeds_none()
    {
        Api.Answer("api/categories", Tree(feeds: Fund.Id));
        Api.Respond($"api/rubros/{MonthlyId}/accounts", HttpStatusCode.InternalServerError);
        var page = Open();

        Edit(page, "Ahorro", "Aporte mensual");
        Choose(page, "tree-item-parent", "Comida › Mercado");
        DialogButton(page, "Guardar");

        page.WaitForAssertion(() => Assert.Single(Api.To($"api/rubros/{MonthlyId}", "PUT")));
        Assert.Null(Api.Body<EditRubroRequest>(Api.To($"api/rubros/{MonthlyId}", "PUT").Single()).FedAccountId);
    }

    [Fact]
    public void A_refused_account_with_its_field_hidden_shows_above_the_buttons()
    {
        Api.Answer("api/categories", Tree(feeds: Fund.Id));
        Api.Respond($"api/rubros/{MonthlyId}/accounts", HttpStatusCode.InternalServerError);
        Api.Raw($"api/rubros/{MonthlyId}", HttpStatusCode.BadRequest, FakeApi.Problem("fedAccountId"), "PUT");
        var page = Open();

        Edit(page, "Ahorro", "Aporte mensual");
        page.WaitForAssertion(() => page.Find(".mud-dialog .tree-item-name input"));
        DialogButton(page, "Guardar");

        page.WaitForAssertion(() => Assert.Contains("Solo un rubro de una categoría de ahorro alimenta una cuenta.", page.Find(".mud-dialog .general-error").TextContent, StringComparison.Ordinal));
    }

    private void Feedable(Guid rubro, params AccountResponse[] accounts) => Feedable(rubro, current: null, accounts);

    private void Feedable(Guid rubro, Guid? current, params AccountResponse[] accounts) =>
        Api.Answer($"api/rubros/{rubro}/accounts", new RubroAccountsResponse(current, [.. accounts.Select(a => new FeedableAccountResponse(a.Id, a.Name))]));

    private static void Edit(IRenderedComponent<Routes> page, string category, string rubro)
    {
        page.FindAll(".tree-category").Single(c => c.QuerySelector("h2")!.TextContent == category).QuerySelector(".mud-expand-panel-header")!.Click();
        page.WaitForAssertion(() => page.Find($"button[aria-label='Acciones de «{rubro}»']"));
        MenuAction(page, $"Acciones de «{rubro}»", "Editar");
    }

    private IRenderedComponent<Routes> Open()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("/categories");
        var page = Render<Routes>();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll(".tree-category")));
        return page;
    }
}
