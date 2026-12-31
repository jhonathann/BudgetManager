using BudgetManager.Domain.Members;
using BudgetManager.Infrastructure.Auth;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace BudgetManager.Browser.Tests;

/// <summary>
/// Familia's look where budget.css overrides MudBlazor, and a ⋮ menu closing before its item's dialog (SheetMenuItem),
/// in a real browser (#91, D28: checked after each MudBlazor update). Names are made up (D12).
/// </summary>
public sealed class FamilyLayoutTests(BrowserDatabase database, BrowserFixture browser) : BrowserTest(database, browser)
{
    private const string Muted = "rgb(149, 168, 151)"; // --text-muted, #95A897

    [BrowserFact]
    public async Task On_a_phone_nuevo_codigo_is_a_44px_key_and_the_revoked_line_a_44px_target()
    {
        var tab = await PairAnaAsync();
        await LuisWithARevokedPhoneAsync();
        await tab.SetViewportSizeAsync(390, 844);
        await tab.GotoAsync("/members");
        var luis = tab.Locator(".family-member", new() { HasText = "Luis" });

        var code = luis.Locator(".family-new-code");
        await Expect(code).ToBeVisibleAsync();
        await Expect(code.Locator(".wide-only")).ToBeHiddenAsync(); // the key alone, its name in aria-label
        var box = (await code.BoundingBoxAsync())!;
        Assert.Equal((44, 44), ((int)Math.Round(box.Width), (int)Math.Round(box.Height)));
        await AssertIconCenteredAsync(code);

        var toggle = luis.Locator(".device-revoked-toggle");
        Assert.True((await toggle.BoundingBoxAsync())!.Height >= 44);
        await toggle.ClickAsync();
        var revoked = luis.Locator(".device.revoked");
        await Expect(revoked).ToHaveCSSAsync("opacity", "1"); // quieter by colour, its text at full strength
        await Expect(revoked.Locator(".device-name")).ToHaveCSSAsync("color", Muted);

        var bea = tab.Locator(".family-member.deactivated");
        await Expect(bea.Locator(".family-member-head")).ToHaveCSSAsync("opacity", "1");
        await Expect(bea.Locator(".family-member-name")).ToHaveCSSAsync("color", Muted);
        await Expect(bea.Locator(".family-avatar")).ToHaveCSSAsync("opacity", "0.4");
    }

    [BrowserFact]
    public async Task A_new_code_shows_wide_as_the_pairing_screen_takes_it()
    {
        var tab = await PairAnaAsync();
        await LuisWithARevokedPhoneAsync();
        await tab.GotoAsync("/members");

        await tab.Locator(".family-member", new() { HasText = "Luis" }).Locator(".family-new-code").ClickAsync();

        var code = tab.Locator(".mud-dialog .pairing-code");
        await Expect(code).ToBeVisibleAsync();
        Assert.Equal(0.15, await SpacingAsync(code), 2); // #127: one rule for both (budget.css)
    }

    [BrowserFact]
    public async Task A_menu_item_that_opens_a_dialog_closes_its_menu_first()
    {
        var tab = await PairAnaAsync();
        await LuisWithARevokedPhoneAsync();
        await tab.GotoAsync("/members");

        await tab.Locator("button[aria-label='Opciones de Luis']").ClickAsync();
        await tab.Locator(".sheet-menu .mud-menu-item", new() { HasText = "Cambiar color" }).ClickAsync();

        await Expect(tab.Locator(".mud-dialog")).ToBeVisibleAsync();
        await Expect(tab.Locator(".sheet-menu .mud-menu-item")).ToHaveCountAsync(0); // MudBlazor alone waits for the dialog
    }

    // Luis, an ordinary member, with one phone paired and then revoked; Bea, deactivated.
    private async Task LuisWithARevokedPhoneAsync()
    {
        await using var scope = App.Services.CreateAsyncScope();
        var members = scope.ServiceProvider.GetRequiredService<MemberAdministration>();
        var luis = await members.AddMemberAsync("Luis", Ct);
        var paired = await scope.ServiceProvider.GetRequiredService<PairingService>().RedeemAsync(luis.Code, "Teléfono viejo", DevicePlatform.Web, Ct);
        await using var db = App.Db();
        var ana = db.Members.Single(m => m.DisplayName == "Ana").Id;
        await members.RevokeDeviceAsync(paired!.DeviceId, ana, null, Ct);
        var bea = await members.AddMemberAsync("Bea", Ct); // deactivated
        await members.DeactivateMemberAsync(bea.MemberId, ana, null, Ct);
    }
}
