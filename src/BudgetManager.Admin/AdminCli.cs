using System.Data.Common;
using BudgetManager.Admin.Import;
using BudgetManager.Contracts.Import;
using BudgetManager.Domain.Members;
using BudgetManager.Domain.Refusals;
using BudgetManager.Infrastructure.Auth;
using BudgetManager.Infrastructure.Import;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace BudgetManager.Admin;

/// <summary>The admin tool's commands. Runs on the server, so only someone with server access can use it.</summary>
public static class AdminCli
{
    public const int Success = 0;
    public const int Refused = 1;
    public const int UsageError = 2;
    public const int DatabaseError = 3;
    public const int DatabaseAhead = 4;

    public const string Usage = """
        Usage: BudgetManager.Admin <command> ["<member name>"] [admin|member]

        Commands:
          migrate                    Bring the database schema up to date (a deploy step, before the API starts).
          bootstrap-admin "<name>"   Create the first admin and print a pairing code for their device.
          add-member "<name>"        Create a family member and print a pairing code for their device.
          pair-device "<name>"       Print a new pairing code for an existing member (e.g. a second device).
          set-role "<name>" admin|member
                                     Make a member an admin, or an ordinary member again (never the last admin).
          import --by "<name>" [--dry-run]
                                     Import the spreadsheet history from the file the reader wrote, piped in:
                                     docker compose run --rm -T admin import --by "<name>" < x.import.json
                                     Logged by that member. --dry-run checks everything, then saves nothing.
          import-wealth --by "<name>" [--dry-run]
                                     Import the wealth history (accounts and their records) the same way, from the
                                     file the reader's wealth command wrote. Only while the app has no accounts.

        Each code works once and expires after 10 minutes.

        Exit codes: 0 done, 1 refused, 2 usage, 3 database error (unreachable, wrong password, ...),
        4 the database is ahead of this version (migrate after a rollback: deploy the newer version).
        """;

    /// <summary>The largest import file read: far above a year of the family's budget or all its wealth history (150 KB at most).</summary>
    public const int MaxImportBytes = 16 * 1024 * 1024;

    /// <summary>Runs one command; <paramref name="input"/> is what was piped in (only the import commands read it).</summary>
    public static async Task<int> RunAsync(
        string[] args, IServiceProvider services, Stream input, TextWriter output, TextWriter error, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);

        try
        {
            // One line per command; anything else gets the usage text.
            return args switch
            {
                ["migrate"] => await MigrateAsync(services, output, error, cancellationToken),
                [("bootstrap-admin" or "add-member" or "pair-device") and var command, var name] =>
                    await IssueCodeAsync(command, name, services, output, error, cancellationToken),
                ["set-role", var name, "admin"] => await SetRoleAsync(name, MemberRole.Admin, services, output, error, cancellationToken),
                ["set-role", var name, "member"] => await SetRoleAsync(name, MemberRole.Member, services, output, error, cancellationToken),
                ["import", "--by", var name, .. var options] when options is [] or ["--dry-run"] =>
                    await ImportHistoryAsync(name, dryRun: options.Length > 0, services, input, output, error, cancellationToken),
                ["import-wealth", "--by", var name, .. var options] when options is [] or ["--dry-run"] =>
                    await ImportWealthAsync(name, dryRun: options.Length > 0, services, input, output, error, cancellationToken),
                _ => await UsageAsync(error),
            };
        }
        catch (Exception exception) when (DatabaseFailure(exception) is { } failure)
        {
            // One clear line for the operator instead of a stack trace. Database messages name the host and
            // user, never the password.
            await error.WriteLineAsync($"Database error: {failure.Message}");
            return DatabaseError;
        }
    }

    /// <summary>A database failure, or the one a save wraps (EF Core's update exception, which the tool can't name).</summary>
    private static Exception? DatabaseFailure(Exception exception) =>
        exception is DbException or InvalidOperationException ? exception : exception.InnerException as DbException;

    private static Task<int> ImportHistoryAsync(
        string name, bool dryRun, IServiceProvider services, Stream input, TextWriter output, TextWriter error, CancellationToken cancellationToken) =>
        ImportCommand.RunAsync<ImportRequest>(
            "import", input, error,
            async request => await ImportReports.WriteAsync(
                await services.GetRequiredService<HistoryImport>().ApplyAsync(request, name, dryRun, cancellationToken), output),
            cancellationToken);

    private static Task<int> ImportWealthAsync(
        string name, bool dryRun, IServiceProvider services, Stream input, TextWriter output, TextWriter error, CancellationToken cancellationToken) =>
        ImportCommand.RunAsync<WealthImportRequest>(
            "import-wealth", input, error,
            async request => await ImportReports.WriteAsync(
                await services.GetRequiredService<WealthImport>().ApplyAsync(request, name, dryRun, cancellationToken), output),
            cancellationToken);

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
        catch (RefusalException refusal)
        {
            await error.WriteLineAsync(refusal.Message);
            return Refused;
        }
    }

    private static async Task<int> SetRoleAsync(
        string name, MemberRole role, IServiceProvider services, TextWriter output, TextWriter error, CancellationToken cancellationToken)
    {
        try
        {
            var changed = await services.GetRequiredService<MemberAdministration>().SetRoleAsync(name, role, cancellationToken);
            var what = role == MemberRole.Admin ? "an admin" : "an ordinary member";
            await output.WriteLineAsync($"{name.Trim()} is {(changed ? "now" : "already")} {what}.");
            return Success;
        }
        catch (RefusalException refusal)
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

    private static async Task<int> MigrateAsync(IServiceProvider services, TextWriter output, TextWriter error, CancellationToken cancellationToken)
    {
        var result = await services.GetRequiredService<DatabaseMigrations>().ApplyAsync(cancellationToken);
        if (result.Unknown.Count > 0)
        {
            await error.WriteLineAsync(
                $"The database has migrations this version doesn't know ({string.Join(", ", result.Unknown)}): a newer " +
                "version migrated it. Nothing was changed. Deploy that version or a newer one instead.");
            return DatabaseAhead;
        }

        await output.WriteLineAsync(result.Pending.Count == 0
            ? "The database is up to date."
            : $"The database is up to date. Pending when this run started ({result.Pending.Count}): {string.Join(", ", result.Pending)}");
        return Success;
    }
}
