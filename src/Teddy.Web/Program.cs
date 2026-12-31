using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Teddy.Ui.Shell;

namespace Teddy.Web;

[ExcludeFromCodeCoverage(Justification = "Browser entry point: only mounts the shared Routes component and registers its services, which Teddy.Ui.Tests cover.")]
internal static class Program
{
    private static async Task Main(string[] args)
    {
        var builder = WebAssemblyHostBuilder.CreateDefault(args);
        builder.RootComponents.Add<Routes>("#app");
        builder.RootComponents.Add<HeadOutlet>("head::after");
        builder.Services.AddBudgetUi(new Uri(builder.HostEnvironment.BaseAddress));

        await builder.Build().RunAsync();
    }
}
