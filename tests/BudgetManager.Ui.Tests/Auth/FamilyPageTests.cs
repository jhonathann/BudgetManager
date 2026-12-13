using System.Net;
using BudgetManager.Contracts.Auth;
using BudgetManager.Domain.Members;
using BudgetManager.Ui.Shell;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace BudgetManager.Ui.Tests.Auth;

public class FamilyPageTests : UiTestContext
{
    private static readonly MeResponse AdminMe = Member with { Role = MemberRole.Admin, DisplayName = "Admin" };
    private static readonly DeviceResponse ThisDevice = Device("Mi portátil", AdminMe.DeviceId);
    private static readonly DeviceResponse Phone = Device("Teléfono de Luis");
    private static readonly MemberResponse Me = new(AdminMe.MemberId, "Admin", MemberRole.Admin, null, [ThisDevice]);
    private static readonly MemberResponse Luis = new(Guid.CreateVersion7(), "Luis", MemberRole.Member, null,
        [Phone, Device("Tableta vieja") with { RevokedAt = Now, RevokedReason = RevocationReason.Admin }]);
    private static readonly MemberResponse Former = new(Guid.CreateVersion7(), "Ex", MemberRole.Member, Now, []);
    private static readonly PairingCodeResponse Code = new(Luis.Id, "K7QM-2XPF", Now.AddMinutes(10));

    public FamilyPageTests()
    {
        Api.Answer("api/me", AdminMe);
        Api.Answer("api/members", new List<MemberResponse> { Me, Luis, Former });
    }

    [Fact]
    public void Members_and_their_devices_are_listed_with_what_an_admin_can_do()
    {
        var page = Open();

        var cards = page.FindAll(".member");
        Assert.Equal(["Admin", "Luis", "Ex"], cards.Select(c => c.QuerySelector("h2")!.TextContent));
        Assert.Contains("Administrador", cards[0].TextContent, StringComparison.Ordinal);
        Assert.Contains("Desactivado", cards[2].TextContent, StringComparison.Ordinal);
        Assert.Equal(["Nuevo código"], Buttons(cards[0]));                  // not themselves, not their own device
        Assert.Equal(["Nuevo código", "Desactivar", "Revocar"], Buttons(cards[1]));
        Assert.Empty(Buttons(cards[2]));                                    // deactivated: nothing to do
        Assert.Contains("Este dispositivo", cards[0].TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void While_the_list_loads_it_says_so()
    {
        var release = Api.Hold("api/members");

        var page = Render<FamilyPageHost>();

        page.WaitForAssertion(() => page.Find("[aria-label='Cargando']"));
        release.SetResult();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll(".member")));
    }

    [Fact]
    public void Only_an_admin_sees_the_family()
    {
        Api.Answer("api/me", Member);

        var page = Render<FamilyPageHost>();

        page.WaitForAssertion(() => Assert.Contains("Solo quien administra", page.Markup, StringComparison.Ordinal));
        Assert.Empty(Api.To("api/members"));
    }

    [Fact]
    public void A_list_that_cannot_be_loaded_offers_to_retry()
    {
        Api.Fail("api/members", HttpStatusCode.InternalServerError);
        var page = Render<FamilyPageHost>();
        page.WaitForAssertion(() => Assert.Contains("No se pudo cargar la familia", page.Markup, StringComparison.Ordinal));

        Api.Answer("api/members", new List<MemberResponse> { Me });
        page.FindAll("button").Single(b => b.TextContent.Contains("Reintentar", StringComparison.Ordinal)).Click();

        page.WaitForAssertion(() => Assert.Single(page.FindAll(".member")));
    }

    [Fact]
    public void Adding_a_member_shows_their_code_as_a_qr_and_refreshes_the_list()
    {
        Api.Answer("api/members", Code, "POST", HttpStatusCode.Created);
        var page = Open();

        page.Find("form input").Change(" Luis ");
        page.Find("form").Submit();

        page.WaitForAssertion(() => page.Find(".mud-dialog img"));
        var dialog = page.Find(".mud-dialog");
        Assert.Contains("Código para Luis", dialog.TextContent, StringComparison.Ordinal);
        Assert.Equal("K7QM-2XPF", dialog.QuerySelector(".pairing-code")!.TextContent);
        Assert.StartsWith("data:image/png;base64,", dialog.QuerySelector("img")!.GetAttribute("src"), StringComparison.Ordinal);
        var sent = Assert.Single(Api.To("api/members", "POST"));
        Assert.Contains("\"displayName\":\"Luis\"", Api.Bodies[sent], StringComparison.Ordinal);

        page.FindAll(".mud-dialog button").Single(b => b.TextContent.Contains("Listo", StringComparison.Ordinal)).Click();
        page.WaitForAssertion(() => Assert.Equal(2, Api.To("api/members").Count()));
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, "El nombre debe tener entre 1 y 100 caracteres.")]
    [InlineData(HttpStatusCode.Conflict, "Ya hay un miembro con ese nombre (activo o desactivado).")]
    [InlineData(HttpStatusCode.InternalServerError, "No se pudo agregar el miembro. Inténtalo de nuevo.")]
    public void A_member_that_cannot_be_added_says_why(HttpStatusCode status, string message)
    {
        Api.Fail("api/members", status, "POST");
        var page = Open();

        page.Find("form input").Change("Luis");
        page.Find("form").Submit();

        page.WaitForAssertion(() => Assert.Equal(message, page.Find(".mud-alert-message").TextContent.Trim()));
    }

    [Fact]
    public void A_name_is_needed()
    {
        var page = Open();

        page.Find("form").Submit();

        Assert.Equal("Escribe el nombre del nuevo miembro.", page.Find(".mud-alert-message").TextContent.Trim());
        Assert.Empty(Api.To("api/members", "POST"));
    }

    [Fact]
    public void A_new_code_for_a_member_shows_it()
    {
        Api.Answer($"api/members/{Luis.Id}/pairing-codes", Code, "POST");
        var page = Open();

        Click(page, 1, "Nuevo código");

        page.WaitForAssertion(() => Assert.Contains("Código para Luis", page.Find(".mud-dialog").TextContent, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError, "No se pudo generar el código. Inténtalo de nuevo.", 1)]
    [InlineData(HttpStatusCode.NotFound, "Ya no existe: la lista se actualizó.", 2)] // gone meanwhile: reload
    public void A_code_that_cannot_be_issued_says_so(HttpStatusCode status, string message, int loads)
    {
        Api.Fail($"api/members/{Luis.Id}/pairing-codes", status, "POST");
        var page = Open();

        Click(page, 1, "Nuevo código");

        page.WaitForAssertion(() => Assert.Contains(message, page.Markup, StringComparison.Ordinal));
        Assert.Equal(loads, Api.To("api/members").Count());
    }

    [Fact]
    public void Deactivating_a_member_after_confirming_refreshes_the_list()
    {
        Api.Fail($"api/members/{Luis.Id}/deactivate", HttpStatusCode.NoContent, "POST");
        var page = Open();

        Click(page, 1, "Desactivar");
        Confirm(page, "Desactivar");

        page.WaitForAssertion(() => Assert.Equal(2, Api.To("api/members").Count()));
        Assert.Single(Api.To($"api/members/{Luis.Id}/deactivate", "POST"));
    }

    [Fact]
    public void Cancelling_a_deactivation_changes_nothing()
    {
        var page = Open();

        Click(page, 1, "Desactivar");
        Confirm(page, "Cancelar");

        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".mud-dialog")));
        Assert.Empty(Api.To($"api/members/{Luis.Id}/deactivate", "POST"));
    }

    [Fact]
    public void Revoking_a_device_after_confirming_refreshes_the_list()
    {
        Api.Fail($"api/devices/{Phone.Id}/revoke", HttpStatusCode.NoContent, "POST");
        var page = Open();

        Click(page, 1, "Revocar");
        Confirm(page, "Revocar");

        page.WaitForAssertion(() => Assert.Equal(2, Api.To("api/members").Count()));
    }

    [Fact]
    public void A_device_that_cannot_be_revoked_says_so()
    {
        Api.Fail($"api/devices/{Phone.Id}/revoke", HttpStatusCode.Conflict, "POST");
        var page = Open();

        Click(page, 1, "Revocar");
        Confirm(page, "Revocar");

        page.WaitForAssertion(() => Assert.Contains("No se pudo revocar el dispositivo. Inténtalo de nuevo.", page.Markup, StringComparison.Ordinal));
    }

    private IRenderedComponent<FamilyPageHost> Open()
    {
        var page = Render<FamilyPageHost>();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll(".member")));
        return page;
    }

    private static IEnumerable<string> Buttons(AngleSharp.Dom.IElement card) =>
        card.QuerySelectorAll("button").Select(b => b.TextContent.Trim());

    private static void Click(IRenderedComponent<FamilyPageHost> page, int card, string button) =>
        page.FindAll(".member")[card].QuerySelectorAll("button").Single(b => b.TextContent.Trim() == button).Click();

    private static void Confirm(IRenderedComponent<FamilyPageHost> page, string button)
    {
        page.WaitForAssertion(() => page.Find(".mud-dialog"));
        page.FindAll(".mud-dialog button").Single(b => b.TextContent.Contains(button, StringComparison.Ordinal)).Click();
    }

    private static DeviceResponse Device(string name, Guid? id = null) =>
        new(id ?? Guid.CreateVersion7(), name, DevicePlatform.Android, Now.AddDays(-3), Now.AddHours(-1), null, null, null, null);
}

/// <summary>The family page inside a signed-in session, with the dialog provider it needs.</summary>
public sealed class FamilyPageHost : ComponentBase
{
    [Inject]
    private BudgetManager.Ui.Auth.DeviceSession Session { get; set; } = null!;

    protected override Task OnInitializedAsync() => Session.StartAsync();

    protected override void BuildRenderTree(Microsoft.AspNetCore.Components.Rendering.RenderTreeBuilder builder)
    {
        builder.OpenComponent<MudBlazor.MudPopoverProvider>(0);
        builder.CloseComponent();
        builder.OpenComponent<MudBlazor.MudDialogProvider>(1);
        builder.CloseComponent();
        builder.OpenComponent<MudBlazor.MudSnackbarProvider>(2);
        builder.CloseComponent();
        if (Session.State == BudgetManager.Ui.Auth.SessionState.SignedIn)
        {
            builder.OpenComponent<BudgetManager.Ui.Auth.FamilyPage>(3);
            builder.CloseComponent();
        }
    }
}
