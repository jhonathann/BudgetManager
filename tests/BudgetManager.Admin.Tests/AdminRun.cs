using System.Text;
using BudgetManager.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace BudgetManager.Admin.Tests;

/// <summary>Runs one admin command as on the server: its services, what was piped in, and what it printed.</summary>
internal static class AdminRun
{
    public static async Task<(int ExitCode, string Output, string Error)> RunAsync(string connectionString, string input, params string[] args)
    {
        await using var piped = new MemoryStream(Encoding.UTF8.GetBytes(input));
        return await RunAsync(connectionString, piped, args);
    }

    public static async Task<(int ExitCode, string Output, string Error)> RunAsync(string connectionString, Stream piped, params string[] args)
    {
        await using var services = new ServiceCollection()
            .AddBudgetInfrastructure(TestSettings.Configuration(connectionString))
            .BuildServiceProvider();
        await using var scope = services.CreateAsyncScope();
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exitCode = await AdminCli.RunAsync(args, scope.ServiceProvider, piped, output, error, TestContext.Current.CancellationToken);

        return (exitCode, output.ToString(), error.ToString());
    }
}
