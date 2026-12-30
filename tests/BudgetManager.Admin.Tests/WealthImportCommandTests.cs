using System.Text.Json;
using BudgetManager.Contracts;

namespace BudgetManager.Admin.Tests;

/// <summary>
/// <c>import-wealth</c> (#182): the file piped in, as on the server. What it shares with <c>import</c> is tested in
/// <see cref="ImportCommandTests"/>. The file is <see cref="WealthImportSamples.Valid"/> (made up, D12).
/// </summary>
public class WealthImportCommandTests(PostgresFixture postgres)
{
    private static readonly string Sample = JsonSerializer.Serialize(WealthImportSamples.Valid(), ContractJson.Options);

    private static readonly string Reading = $"Reading the import file from standard input...{Environment.NewLine}";

    [Fact]
    public async Task A_dry_run_prints_what_it_would_import_then_the_import_does_it_once()
    {
        var database = await postgres.CreateDatabaseAsync();
        Assert.Equal(AdminCli.Success, (await AdminRun.RunAsync(database, "", "bootstrap-admin", "Ana")).ExitCode);

        var dryRun = await AdminRun.RunAsync(database, Sample, "import-wealth", "--by", "Ana", "--dry-run");
        var import = await AdminRun.RunAsync(database, Sample, "import-wealth", "--by", "Ana");
        var again = await AdminRun.RunAsync(database, Sample, "import-wealth", "--by", "Ana");

        // The XIRR of 1,000,000 put in, 50,000.5 taken out after 181 days and 1,100,000 left after 365 (worked out apart).
        var summary = """
            Accounts: 2, with 4 records, logged by Ana.
            Fondo A at Banco Uno (Investment, Ana): 3 records, 2025-01-01 to 2026-01-01; put in 949,999.5, value 1,100,000, XIRR 15.37 %.
            Casa (Asset, the family): 1 records, 2026-01-01 to 2026-01-01; value 300,000,000.
            Followed accounts together: put in 949,999.5, value 1,100,000, XIRR 15.37 %.

            """.ReplaceLineEndings(Environment.NewLine);
        Assert.Equal((0, $"Dry run: everything was checked and nothing was saved. Run it again without --dry-run to import.{Environment.NewLine}{summary}", Reading), dryRun);
        Assert.Equal((0, $"Imported.{Environment.NewLine}{summary}", Reading), import);
        Assert.Equal(
            (AdminCli.Refused, "", $"{Reading}The app already has 2 accounts (archived ones count): the import only fills an empty «Patrimonio». Nothing was imported.{Environment.NewLine}"),
            again);
    }

    [Fact]
    public async Task Without_a_followed_account_there_is_no_rate()
    {
        var database = await postgres.CreateDatabaseAsync();
        Assert.Equal(AdminCli.Success, (await AdminRun.RunAsync(database, "", "bootstrap-admin", "Ana")).ExitCode);
        var file = WealthImportSamples.Valid() with { Accounts = [WealthImportSamples.Valid().Accounts![1]] };

        var (exitCode, output, _) = await AdminRun.RunAsync(database, JsonSerializer.Serialize(file, ContractJson.Options), "import-wealth", "--by", "Ana");

        Assert.Equal(AdminCli.Success, exitCode);
        Assert.EndsWith($"Followed accounts together: put in 0, value 0, XIRR none.{Environment.NewLine}", output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("", AdminCli.UsageError, "Nothing was piped in. Run it as: docker compose run --rm -T admin import-wealth --by \"<name>\" < x.import.json")]
    [InlineData("{ \"firstMonth\": \"2026-01-01\" }", AdminCli.Refused, "accounts: Missing. Nothing was imported.")] // the budget's file
    public async Task A_wrong_file_is_refused(string piped, int expected, string message)
    {
        var (exitCode, output, error) = await AdminRun.RunAsync(postgres.ConnectionString, piped, "import-wealth", "--by", "Ana");

        Assert.Equal((expected, "", Reading + message), (exitCode, output, error.TrimEnd()));
    }
}
