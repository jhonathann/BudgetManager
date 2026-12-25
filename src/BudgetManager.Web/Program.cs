using System.Diagnostics.CodeAnalysis;
using BudgetManager.Ui.Outbox;
using BudgetManager.Ui.Shell;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;

namespace BudgetManager.Web;

[ExcludeFromCodeCoverage(Justification = "Browser entry point: only mounts the shared Routes component and registers its services (and the browser's outbox store), which BudgetManager.Ui.Tests cover.")]
internal static class Program
{
    private static async Task Main(string[] args)
    {
        var builder = WebAssemblyHostBuilder.CreateDefault(args);
        builder.RootComponents.Add<Routes>("#app");
        builder.RootComponents.Add<HeadOutlet>("head::after");
        builder.Services.AddBudgetUi(new Uri(builder.HostEnvironment.BaseAddress));
        builder.Services.AddAppOutbox<IndexedDbOutboxStore>();

        await builder.Build().RunAsync();
    }
}
