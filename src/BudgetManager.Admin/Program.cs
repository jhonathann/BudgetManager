using System.Diagnostics.CodeAnalysis;
using BudgetManager.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace BudgetManager.Admin;

[ExcludeFromCodeCoverage(Justification = "Process entry point: only builds configuration and services, then hands over to AdminCli, which is fully tested.")]
internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        // Configuration comes from appsettings.json, appsettings.{DOTNET_ENVIRONMENT}.json next to the
        // executable, and environment variables (ConnectionStrings__Budget, Auth__PairingCodeKey).
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { ContentRootPath = AppContext.BaseDirectory });
        builder.Services.AddBudgetInfrastructure(builder.Configuration);

        using var host = builder.Build();
        await using var scope = host.Services.CreateAsyncScope();
        await using var input = Console.OpenStandardInput();
        return await AdminCli.RunAsync(args, scope.ServiceProvider, input, Console.Out, Console.Error);
    }
}
