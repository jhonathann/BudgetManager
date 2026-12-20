using System.Text.Json;
using BudgetManager.Contracts;
using BudgetManager.Contracts.Import;
using BudgetManager.Domain.Categories;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BudgetManager.Admin.Tests;

/// <summary>
/// <c>import</c> (#27, D30): the file piped in, as on the server, against a fresh database with Ana and Luis. The file is
/// <see cref="ImportSamples.Valid"/> (made up, D12).
/// </summary>
public class ImportCommandTests(PostgresFixture postgres)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly string Sample = JsonSerializer.Serialize(ImportSamples.Valid(), ContractJson.Options);

    private static readonly string Reading = $"Reading the import file from standard input...{Environment.NewLine}";

    [Fact]
    public async Task A_dry_run_prints_what_it_would_import_then_the_import_does_it_once()
    {
        var database = await FamilyAsync();

        var dryRun = await AdminRun.RunAsync(database, Sample, "import", "--by", "Ana", "--dry-run");
        var import = await AdminRun.RunAsync(database, Sample, "import", "--by", "Ana");
        var again = await AdminRun.RunAsync(database, Sample, "import", "--by", "Ana");

        const string Summary = """
            Months: 2026-01 to 2026-02, logged by Ana.
            Categories: 2 created, 0 already there. Concepts: 4 created, 0 already there. Rubros: 4 created, 0 already there.
            Income: 4 entries, 5,500,000.
            Shares: 4.
            Movements: 4, 96,550.5.

            """;
        Assert.Equal((0, $"Dry run: everything was checked and nothing was saved. Run it again without --dry-run to import.{Environment.NewLine}{Lines(Summary)}", Reading), dryRun);
        Assert.Equal((0, $"Imported.{Environment.NewLine}{Lines(Summary)}", Reading), import);
        Assert.Equal((AdminCli.Refused, ""), (again.ExitCode, again.Output));
        Assert.Equal(
            $"{Reading}The app already has 4 income entries, 4 movements and 2 months of saved shares dated on or before 2026-02-28: the import " +
            $"only fills a history that is empty up to there. Nothing was imported.{Environment.NewLine}",
            again.Error);
        await using var db = Db(database);
        Assert.Equal(4, await db.Movements.CountAsync(Ct));
    }

    [Fact]
    public async Task A_category_already_there_shows_its_opening_balance_change()
    {
        var database = await FamilyAsync();
        await using (var db = Db(database))
        {
            db.Categories.Add(new Category { Name = "Hogar", OpeningBalance = 0m });
            await db.SaveChangesAsync(Ct);
        }

        var (exitCode, output, _) = await AdminRun.RunAsync(database, Sample, "import", "--by", "Ana", "--dry-run");

        Assert.Equal(AdminCli.Success, exitCode);
        Assert.Contains($"Categories: 1 created, 1 already there.", output, StringComparison.Ordinal);
        Assert.Contains($"{Environment.NewLine}Opening balance of Hogar: 0 -> 150,000.5.{Environment.NewLine}Income:", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_file_saved_with_a_byte_order_mark_is_read()
    {
        var (exitCode, output, _) = await AdminRun.RunAsync(await FamilyAsync(), "\uFEFF" + Sample, "import", "--by", "Ana", "--dry-run");

        Assert.Equal(AdminCli.Success, exitCode);
        Assert.StartsWith("Dry run:", output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("  \n")]
    [InlineData("\uFEFF")]
    public async Task Nothing_piped_in_says_how_to_run_it(string piped)
    {
        var (exitCode, output, error) = await AdminRun.RunAsync(postgres.ConnectionString, piped, "import", "--by", "Ana");

        Assert.Equal((AdminCli.UsageError, ""), (exitCode, output));
        Assert.Equal($"{Reading}Nothing was piped in. Run it as: docker compose run --rm -T admin import --by \"<name>\" < x.import.json", error.TrimEnd());
    }

    [Fact]
    public async Task A_file_too_large_to_be_an_import_file_is_refused_unread()
    {
        await using var huge = new Endless(2L * AdminCli.MaxImportBytes);

        var (exitCode, output, error) = await AdminRun.RunAsync(postgres.ConnectionString, huge, "import", "--by", "Ana");

        Assert.Equal(AdminCli.MaxImportBytes + 1, huge.BytesRead); // it stopped reading past the limit
        Assert.Equal((AdminCli.Refused, ""), (exitCode, output));
        Assert.Equal($"{Reading}That's more than 16 MB: not an import file. Nothing was imported.", error.TrimEnd());
    }

    [Theory]
    [InlineData("{ \"firstMonth\": ", "That isn't an import file: ")]
    [InlineData("{ \"income\": [{ \"kind\": \"lottery\" }] }", "That isn't an import file: ")]
    [InlineData("null", "$: The file holds nothing (null). Nothing was imported.")]
    [InlineData("{}", "firstMonth: Missing. Nothing was imported.")]
    public async Task A_file_the_reader_did_not_write_is_refused(string piped, string message)
    {
        var (exitCode, output, error) = await AdminRun.RunAsync(postgres.ConnectionString, piped, "import", "--by", "Ana");

        Assert.Equal((AdminCli.Refused, ""), (exitCode, output));
        Assert.StartsWith(Reading + message, error, StringComparison.Ordinal);
        Assert.EndsWith($"Nothing was imported.{Environment.NewLine}", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_refusal_names_where_it_is_in_the_file()
    {
        var file = ImportSamples.Valid();
        file = file with { Movements = [file.Movements![0] with { Amount = 0m }] };

        var (exitCode, _, error) = await AdminRun.RunAsync(postgres.ConnectionString, JsonSerializer.Serialize(file, ContractJson.Options), "import", "--by", "Ana");

        Assert.Equal(AdminCli.Refused, exitCode);
        Assert.Equal($"{Reading}movements[0].amount: A movement isn't 0: positive for a purchase, negative for a refund. Nothing was imported.", error.TrimEnd());
    }

    [Fact]
    public async Task A_member_that_is_not_there_is_refused_at_by()
    {
        var (exitCode, _, error) = await AdminRun.RunAsync(await FamilyAsync(), Sample, "import", "--by", "Zed");

        Assert.Equal(AdminCli.Refused, exitCode);
        Assert.Equal($"{Reading}--by: No active member is named 'Zed'. Nothing was imported.", error.TrimEnd());
    }

    [Fact]
    public async Task A_database_failure_while_saving_is_one_line_and_nothing_is_saved()
    {
        var database = await FamilyAsync();
        await using var db = Db(database);
        await db.Database.ExecuteSqlRawAsync(
            "CREATE FUNCTION refuse_test_rows() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'made-up failure'; END $$; " +
            "CREATE TRIGGER refuse_test_rows BEFORE INSERT ON movements FOR EACH ROW EXECUTE FUNCTION refuse_test_rows();",
            Ct);

        var (exitCode, output, error) = await AdminRun.RunAsync(database, Sample, "import", "--by", "Ana");

        Assert.Equal((AdminCli.DatabaseError, ""), (exitCode, output));
        Assert.Equal($"{Reading}Database error: P0001: made-up failure", error.TrimEnd());
        Assert.False(await db.Categories.AnyAsync(Ct) || await db.IncomeEntries.AnyAsync(Ct));
    }

    /// <summary>A stream of <paramref name="length"/> bytes that are never stored, counting how many were read.</summary>
    private sealed class Endless(long length) : Stream
    {
        public long BytesRead { get; private set; }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => length;

        public override long Position { get => BytesRead; set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var n = (int)Math.Min(count, length - BytesRead);
            Array.Fill(buffer, (byte)'x', offset, n);
            BytesRead += n;
            return n;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private static string Lines(string text) => text.ReplaceLineEndings(Environment.NewLine);

    private static BudgetDbContext Db(string database) => new(BudgetDatabase.CreateOptions(database));

    /// <summary>A fresh database with Ana (the admin) and Luis.</summary>
    private async Task<string> FamilyAsync()
    {
        var database = await postgres.CreateDatabaseAsync();
        Assert.Equal(AdminCli.Success, (await AdminRun.RunAsync(database, "", "bootstrap-admin", "Ana")).ExitCode);
        Assert.Equal(AdminCli.Success, (await AdminRun.RunAsync(database, "", "add-member", "Luis")).ExitCode);
        return database;
    }
}
