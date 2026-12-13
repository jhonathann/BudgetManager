using BudgetManager.Ui.Shell;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace BudgetManager.Ui.Tests.Shell;

public class ShellTests : UiTestContext
{
    [Fact]
    public async Task The_home_page_greets_whoever_is_signed_in()
    {
        await Session.StartAsync();

        var home = Render<Home>();

        Assert.Equal("Hola, Ana", home.Find("h1").TextContent);
        Assert.Contains("lo planeado, lo gastado y lo que queda", home.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void The_not_found_page_links_back_home()
    {
        var page = Render<NotFound>();

        Assert.Equal("Página no encontrada", page.Find("h1").TextContent);
        Assert.Equal("", page.Find("a").GetAttribute("href"));
    }

    [Fact]
    public void The_layout_shows_the_app_bar_and_the_menu()
    {
        var layout = Render<MainLayout>(p => p.Add(l => l.Body, (RenderFragment)(b => b.AddContent(0, "Contenido"))));

        Assert.Contains("Presupuesto", layout.Find("header").TextContent, StringComparison.Ordinal);
        Assert.Contains("Contenido", layout.Find(".mud-main-content").TextContent, StringComparison.Ordinal);
        Assert.Contains("Inicio", layout.Find("nav").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void The_menu_button_opens_and_closes_the_menu()
    {
        var layout = Render<MainLayout>(p => p.Add(l => l.Body, (RenderFragment)(_ => { })));
        bool MenuOpen() => layout.Find(".mud-drawer").ClassList.Contains("mud-drawer--open");

        Assert.False(MenuOpen());
        layout.Find("button[aria-label='Menú']").Click();
        Assert.True(MenuOpen());
        layout.Find("button[aria-label='Menú']").Click();
        Assert.False(MenuOpen());
    }

    [Theory]
    [InlineData("/", "Hola, Ana")]
    [InlineData("/no-existe", "Página no encontrada")]
    public void The_router_shows_each_path_inside_the_layout(string path, string heading)
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(path);

        var app = Render<Routes>();

        Assert.Equal(heading, app.Find("h1").TextContent);
        Assert.Contains("Presupuesto", app.Find("header").TextContent, StringComparison.Ordinal);
    }
}
