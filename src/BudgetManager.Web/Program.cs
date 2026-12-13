using System.Diagnostics.CodeAnalysis;
using BudgetManager.Ui.Shell;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;

namespace BudgetManager.Web;

[ExcludeFromCodeCoverage(Justification = "Browser entry point: only mounts the shared Routes component and registers its services, which BudgetManager.Ui.Tests cover.")]
internal static class Program
{
    private static async Task Main(string[] args)
    {
        var builder = WebAssemblyHostBuilder.CreateDefault(args);
        builder.RootComponents.Add<Routes>("#app");
        builder.RootComponents.Add<HeadOutlet>("head::after");
        builder.Services.AddBudgetUi();
        builder.Services.AddScoped(_ => new HttpClient { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) });

        await builder.Build().RunAsync();
    }
}
