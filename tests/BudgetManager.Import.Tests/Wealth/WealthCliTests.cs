using System.Text.Json;
using BudgetManager.Contracts;
using BudgetManager.Contracts.Import;
using BudgetManager.Import.Files;

namespace BudgetManager.Import.Tests.Wealth;

/// <summary>The wealth reader's command line (#182). Everything is made up (D12).</summary>
public sealed class WealthCliTests : IDisposable
{
    private const string Map = """
        { "tabs": [ { "tab": "Fondo A", "kind": "investment", "institution": "Banco Uno", "owner": "Ana" } ],
          "rows": [ { "row": "CASA", "kind": "asset", "name": "Casa", "heldSince": "2025-01-01" } ] }
        """;

    private readonly StringWriter _output = new();
    private readonly StringWriter _error = new();
    private readonly string _out = Temporary("wealth", ".import.json");

    public void Dispose()
    {
        _output.Dispose();
        _error.Dispose();
    }

    [Fact]
    public void Clean_workbooks_are_written_with_their_counts_and_the_check()
    {
        Assert.Equal(ExitCodes.Success, Run(FamilyWealth.Investments()));

        var report = _output.ToString();
        Assert.Contains("note   Fondo A: 1 days with several rows", report, StringComparison.Ordinal);
        Assert.Contains("Casa: 3 records, 2025-01-01 to 2026-02-01.", report, StringComparison.Ordinal);
        Assert.Contains("matches  Fondo A: put in 1,200,000 (sheet 1,200,000), value 1,300,000 (sheet 1,300,000), XIRR 9.1", report, StringComparison.Ordinal);
        Assert.Contains("their flows pooled (the sheet's average weighted by value: 12.00 %).", report, StringComparison.Ordinal);
        Assert.Contains($"Written: {_out}", report, StringComparison.Ordinal);
        var file = JsonSerializer.Deserialize<WealthImportRequest>(File.ReadAllText(_out), ContractJson.Options)!;
        Assert.Equal([3, 3], file.Accounts!.Select(a => a.Records!.Count));
    }

    [Fact]
    public void Figures_that_differ_or_arent_there_are_listed_and_the_file_is_still_written_to_review()
    {
        var book = FamilyWealth.Investments();
        book.Tab("Fondo A")[("C", 3)] = 1_000_000m;
        book.Tab("Fondo A")[("C", 4)] = new TestWorkbook.NotANumber("#REF!");
        book.Tab("Fondo A")[("I", 3)] = new TestWorkbook.NotANumber("#NUM!");

        Assert.Equal(ExitCodes.Success, Run(book));
        Assert.Contains("DIFFERS  Fondo A: put in 1,200,000 (sheet 1,000,000), value 1,300,000 (sheet none)", _output.ToString(), StringComparison.Ordinal);
        Assert.Contains("(sheet none)" + Environment.NewLine, _output.ToString(), StringComparison.Ordinal);
        Assert.True(File.Exists(_out));
    }

    [Fact]
    public void Workbooks_with_errors_write_nothing()
    {
        var book = FamilyWealth.Investments();
        book.Tab("Fondo A")[("C", 25)] = "nada";

        Assert.Equal(ExitCodes.Refused, Run(book));
        Assert.Contains("ERROR  Fondo A!C25", _output.ToString(), StringComparison.Ordinal);
        Assert.Contains("Nothing written", _error.ToString(), StringComparison.Ordinal);
        Assert.False(File.Exists(_out));
    }

    [Theory]
    [InlineData("null", "it is empty")]
    [InlineData("{", "Couldn't read the accounts file")]
    [InlineData("""{ "tabs": [ { "tab": "Fondo A", "kind": "investment", "institutoin": "Banco Uno" } ] }""", "institutoin")] // misspelled
    [InlineData("""{ "tabs": [ { "tab": "Fondo A", "kind": "fund" } ] }""", "kind")]
    [InlineData("""{ "tabs": [], "tabs": [] }""", "tabs")] // twice: which one?
    public void An_accounts_file_that_cant_be_read_is_refused(string map, string message)
    {
        Assert.Equal(ExitCodes.Refused, Run(FamilyWealth.Investments(), map));
        Assert.Contains(message, _error.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(".json")]
    [InlineData(".Accounts.json")] // the ignore rule wouldn't match it on the server or in CI
    public void An_accounts_file_whose_name_isnt_ignored_is_refused(string extension)
    {
        var map = Temporary("family", extension);
        File.WriteAllText(map, Map);

        Assert.Equal(ExitCodes.Refused, Run(FamilyWealth.Investments().Save(), FamilyWealth.Budget().Save(), map, _out));
        Assert.Contains("must end in \".accounts.json\"", _error.ToString(), StringComparison.Ordinal);
        Assert.False(File.Exists(_out));
    }

    [Fact]
    public void Files_that_arent_there_are_refused()
    {
        var (missing, map) = (Temporary("missing", ".xlsx"), MapFile(Map));
        var missingMap = Temporary("missing", ".accounts.json");

        Assert.Equal(ExitCodes.Refused, Run(missing, FamilyWealth.Budget().Save(), map, _out));
        Assert.Equal(ExitCodes.Refused, Run(FamilyWealth.Investments().Save(), missing, map, _out));
        Assert.Equal(ExitCodes.Refused, Run(FamilyWealth.Investments().Save(), FamilyWealth.Budget().Save(), missingMap, _out));
        Assert.Contains($"Couldn't read the accounts file {missingMap}", _error.ToString(), StringComparison.Ordinal);
        Assert.Equal(2, _error.ToString().Split($"Couldn't open the workbook {missing}").Length - 1); // which of the two it was
        Assert.False(File.Exists(_out));
    }

    [Fact]
    public void The_import_files_place_is_checked_first_and_a_failed_write_is_refused()
    {
        Assert.Equal(ExitCodes.Refused, Run(FamilyWealth.Investments().Save(), FamilyWealth.Budget().Save(), MapFile(Map), Temporary("wealth", ".json")));
        Assert.Contains("must end in \".import.json\"", _error.ToString(), StringComparison.Ordinal);

        Directory.CreateDirectory(_out); // a folder already has the name

        Assert.Equal(ExitCodes.Refused, Run(FamilyWealth.Investments()));
        Assert.Contains("Couldn't write", _error.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData()]
    [InlineData("a.xlsx")]
    [InlineData("a.xlsx", "b.xlsx", "--year", "2026", "--accounts", "a.json")]
    [InlineData("a.xlsx", "--year", "2026", "--accounts", "a.json", "--out", "x.import.json", "b.xlsx")]
    [InlineData("a.xlsx", "b.xlsx", "--year", "MMXXVI", "--accounts", "a.json", "--out", "x.import.json")]
    [InlineData("a.xlsx", "b.xlsx", "--year", "0", "--accounts", "a.json", "--out", "x.import.json")]
    [InlineData("a.xlsx", "b.xlsx", "--year", "10000", "--accounts", "a.json", "--out", "x.import.json")]
    [InlineData("a.xlsx", "b.xlsx", "--other", "2026", "--accounts", "a.json", "--out", "x.import.json")]
    [InlineData("a.xlsx", "b.xlsx", "--year", "2026", "--other", "a.json", "--out", "x.import.json")]
    [InlineData("a.xlsx", "b.xlsx", "--year", "2026", "--accounts", "a.json", "--accounts", "b.json")]
    [InlineData("a.xlsx", "b.xlsx", "--year", "2026", "--accounts", "", "--out", "x.import.json")]
    public void Anything_else_shows_how_to_use_it(params string[] args)
    {
        Assert.Equal(ExitCodes.UsageError, ImportCli.Run(["wealth", .. args], _output, _error));
        Assert.Contains("Usage: BudgetManager.Import wealth", _error.ToString(), StringComparison.Ordinal);
    }

    private int Run(TestWorkbook investments, string map = Map) => Run(investments.Save(), FamilyWealth.Budget().Save(), MapFile(map), _out);

    private int Run(string investments, string budget, string accounts, string output) =>
        ImportCli.Run(["wealth", investments, budget, "--year", "2026", "--accounts", accounts, "--out", output], _output, _error);

    private static string MapFile(string map)
    {
        var path = Temporary("family", ".accounts.json");
        File.WriteAllText(path, map);
        return path;
    }

    private static string Temporary(string name, string extension) => Path.Combine(Path.GetTempPath(), $"{name}-{Guid.NewGuid():N}{extension}");
}
