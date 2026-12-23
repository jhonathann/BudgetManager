using System.Net;
using BudgetManager.Domain.Categories;
using BudgetManager.Ui.Categories;
using BudgetManager.Ui.Shell;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;

namespace BudgetManager.Ui.Tests.Categories;

/// <summary>The add/edit dialog on its own: what it sends for what it asked for (Categorías' tests cover the rest).</summary>
public class TreeItemDialogTests : UiTestContext
{
    [Theory]
    [InlineData(false)] // a concept or a rubro: no balance, colour or kind asked, none sent
    [InlineData(true)] // a category: what it starts from
    public async Task The_values_carry_a_category_s_fields_only_when_it_asked_for_them(bool category)
    {
        var fields = category ? new CategoryFields(-5m, "#B69CFF", CategoryKind.Fund) : null;
        var dialogs = Render<MudDialogProvider>();
        TreeItemValues? sent = null;
        var parameters = new DialogParameters<TreeItemDialog>
        {
            { d => d.Title, "Nuevo" },
            { d => d.SaveText, "Agregar" },
            { d => d.Category, fields },
            { d => d.Send, v => { sent = v; return Task.FromResult<ApiResult>(new ApiResult(HttpStatusCode.Created)); } },
            { d => d.Texts, new ChangeTexts("No se pudo.", "Ya no puedes.", new Dictionary<(HttpStatusCode, string), string>()) },
            { d => d.Reload, () => Task.CompletedTask },
        };
        await dialogs.InvokeAsync(() => Services.GetRequiredService<IDialogService>().ShowAsync<TreeItemDialog>(null, parameters));

        dialogs.WaitForAssertion(() => dialogs.Find(".tree-item-name input"));
        // No colours given: a category is offered the whole palette, never an empty picker.
        Assert.Equal(category ? CategoryColors.Palette.Count : 0, dialogs.FindAll(".tree-item-color input").Count);
        dialogs.Find(".tree-item-name input").Input("Mercado");
        dialogs.FindAll("button").Single(b => b.TextContent.Trim() == "Agregar").Click();

        dialogs.WaitForAssertion(() => Assert.NotNull(sent));
        Assert.Equal(new TreeItemValues("Mercado", fields, null), sent);
    }
}
