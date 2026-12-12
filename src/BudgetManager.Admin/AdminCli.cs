using BudgetManager.Infrastructure.Auth;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace BudgetManager.Admin;

/// <summary>The admin tool's commands. Runs on the server, so only someone with server access can use it.</summary>
public static class AdminCli
{
    public const int Success = 0;
    public const int Refused = 1;
    public const int UsageError = 2;

    public const string Usage = """
        Usage: BudgetManager.Admin <command> ["<member name>"]

        Commands:
          migrate                    Bring the database schema up to date (a deploy step, before the API starts).
          bootstrap-admin "<name>"   Create the first admin and print a pairing code for their device.
          add-member "<name>"        Create a family member and print a pairing code for their device.
          pair-device "<name>"       Print a new pairing code for an existing member (e.g. a second device).

        Each code works once and expires after 10 minutes.
        """;

    public static async Task<int> RunAsync(string[] args, IServiceProvider services, TextWriter output, TextWriter error, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);

        // One line per command; anything else gets the usage text.
        return args switch
        {
            ["migrate"] => await MigrateAsync(services, output, cancellationToken),
            [("bootstrap-admin" or "add-member" or "pair-device") and var command, var name] =>
                await IssueCodeAsync(command, name, services, output, error, cancellationToken),
            _ => await UsageAsync(error),
        };
    }

    private static async Task<int> IssueCodeAsync(
        string command, string name, IServiceProvider services, TextWriter output, TextWriter error, CancellationToken cancellationToken)
    {
        var administration = services.GetRequiredService<MemberAdministration>();
        try
        {
            var issued = command switch
            {
                "bootstrap-admin" => await administration.BootstrapAdminAsync(name, cancellationToken),
                "add-member" => await administration.AddMemberAsync(name, cancellationToken),
                _ => await administration.IssueCodeForAsync(name, cancellationToken),
            };

            await output.WriteLineAsync($"Pairing code for {name.Trim()}: {issued.Code}");
            await output.WriteLineAsync($"Valid until {issued.ExpiresAt.UtcDateTime:yyyy-MM-dd HH:mm} UTC. Enter it on the device to pair it.");
            return Success;
        }
        catch (MemberAdministrationException refusal)
        {
            await error.WriteLineAsync(refusal.Message);
            return Refused;
        }
    }

    private static async Task<int> UsageAsync(TextWriter error)
    {
        await error.WriteLineAsync(Usage);
        return UsageError;
    }

    private static async Task<int> MigrateAsync(IServiceProvider services, TextWriter output, CancellationToken cancellationToken)
    {
        var applied = await services.GetRequiredService<DatabaseMigrations>().ApplyAsync(cancellationToken);
        await output.WriteLineAsync(applied.Count == 0
            ? "The database is up to date."
            : $"The database is up to date. Pending when this run started ({applied.Count}): {string.Join(", ", applied)}");
        return Success;
    }
}
