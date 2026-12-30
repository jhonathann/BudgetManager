using System.Text.Json;
using BudgetManager.Contracts;
using BudgetManager.Contracts.Import;
using BudgetManager.Import.Files;

namespace BudgetManager.Import.Tests;

/// <summary>The reader's command line (#27). Everything is made up (D12).</summary>
public sealed class ImportCliTests : IDisposable
{
    private readonly StringWriter _output = new();
    private readonly StringWriter _error = new();

    public void Dispose()
    {
        _output.Dispose();
        _error.Dispose();
    }

    [Fact]
    public void A_clean_workbook_is_written_with_its_counts_and_the_check()
    {
        var output = Path.Combine(Path.GetTempPath(), $"import-{Guid.NewGuid():N}.import.json");

        var code = Run(Family.Workbook().Save(), "--through", "2026-02", "--out", output, "--earner", "SALARIO A=Ana", "--earner", " SALARIO B = Luis ");

        Assert.Equal(ExitCodes.Success, code);
        Assert.Contains("note ", _output.ToString(), StringComparison.Ordinal);
        Assert.Contains("2026-01 to 2026-02: 2 categories, 4 rubros, 6 movements, 4 income entries, 4 shares. Everything matches PPTO. MES", _output.ToString(), StringComparison.Ordinal);
        var file = JsonSerializer.Deserialize<ImportRequest>(File.ReadAllText(output), ContractJson.Options)!;
        Assert.Equal(6, file.Movements!.Count);
        Assert.Contains(file.Income!, i => i.Earner == "Luis");
    }

    [Fact]
    public void Figures_that_differ_from_the_summary_are_listed_and_the_file_is_still_written_to_review()
    {
        var book = Family.Workbook();
        book.Tab("PPTO. MES")[("F", 91)] = 3_000_000m;
        book.Tab("PPTO. MES")[("E", 64)] = 1_000_000m;
        var output = Path.Combine(Path.GetTempPath(), $"import-{Guid.NewGuid():N}.import.json");

        var code = Run(book.Save(), "--through", "2026-02", "--out", output, "--earner", "SALARIO A=Ana", "--earner", "SALARIO B=Luis");

        Assert.Equal(ExitCodes.Success, code);
        Assert.Contains("DIFFERS  Ahorros 2026-02 remaining: read 3,180,000, the sheet says 3,000,000", _output.ToString(), StringComparison.Ordinal);
        Assert.Contains("DIFFERS  Hogar 2026-01 spent: read 1,130,000, the sheet says 1,000,000", _output.ToString(), StringComparison.Ordinal);
        Assert.Contains("2 figures differ from PPTO. MES: review them before applying.", _output.ToString(), StringComparison.Ordinal);
        Assert.True(File.Exists(output));
    }

    [Fact]
    public void A_workbook_with_errors_writes_nothing()
    {
        var output = Path.Combine(Path.GetTempPath(), $"import-{Guid.NewGuid():N}.import.json");

        var code = Run(Family.Workbook().Save(), "--through", "2026-02", "--out", output, "--earner", "SALARIO A=Ana");

        Assert.Equal(ExitCodes.Refused, code);
        Assert.Contains("ERROR  BUDGET!C6", _output.ToString(), StringComparison.Ordinal);
        Assert.Contains("Nothing written", _error.ToString(), StringComparison.Ordinal);
        Assert.False(File.Exists(output));
    }

    [Fact]
    public void A_file_that_cant_be_opened_as_a_workbook_is_refused()
    {
        var notAWorkbook = Path.Combine(Path.GetTempPath(), $"budget-{Guid.NewGuid():N}.xlsx");
        File.WriteAllText(notAWorkbook, "not a workbook");

        Assert.Equal(ExitCodes.Refused, Run(notAWorkbook, "--through", "2026-02", "--out", OutsideTheRepo()));
        Assert.Equal(ExitCodes.Refused, Run(Path.Combine(Path.GetTempPath(), "missing.xlsx"), "--through", "2026-02", "--out", OutsideTheRepo()));
        Assert.Contains("Couldn't open the workbook", _error.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData()]
    [InlineData("--through", "2026-02")]
    [InlineData("book.xlsx", "--through", "2026-02")]
    [InlineData("book.xlsx", "--out", "x.json")]
    [InlineData("book.xlsx", "--through", "diciembre", "--out", "x.json")]
    [InlineData("book.xlsx", "--through", "2026-02", "--out", "x.json", "--earner", "SALARIO A")]
    [InlineData("book.xlsx", "--through", "2026-02", "--out", "x.json", "--earner", "=Ana")]
    [InlineData("book.xlsx", "--through", "2026-02", "--out", "x.json", "--earner", "SALARIO A= ")]
    [InlineData("book.xlsx", "--through", "2026-02", "--out")]
    [InlineData("book.xlsx", "--other", "value")]
    [InlineData("book.xlsx", "--through", "2026-02", "--out", " ")]
    public void Anything_else_shows_how_to_use_it(params string[] args)
    {
        Assert.Equal(ExitCodes.UsageError, ImportCli.Run(args, _output, _error));
        Assert.Contains("Usage: BudgetManager.Import", _error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void The_file_must_end_in_import_json()
    {
        Assert.Equal(ExitCodes.Refused, Run(Family.Workbook().Save(), "--through", "2026-02", "--out", Path.Combine(Path.GetTempPath(), "import.json")));
        Assert.Contains("must end in \".import.json\"", _error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void An_existing_file_isnt_replaced()
    {
        var output = OutsideTheRepo();
        File.WriteAllText(output, "{}");

        Assert.Equal(ExitCodes.Refused, Run(Family.Workbook().Save(), "--through", "2026-02", "--out", output, "--earner", "SALARIO A=Ana", "--earner", "SALARIO B=Luis"));
        Assert.Contains("already exists: choose a new name", _error.ToString(), StringComparison.Ordinal);
        Assert.Equal("{}", File.ReadAllText(output));
    }

    [Theory]
    [InlineData(false)] // a repository's .git folder
    [InlineData(true)]  // a worktree's or submodule's .git file
    public void A_file_inside_a_git_repository_is_refused(bool gitFile)
    {
        var repository = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"repo-{Guid.NewGuid():N}"));
        if (gitFile)
        {
            File.WriteAllText(Path.Combine(repository.FullName, ".git"), "gitdir: elsewhere");
        }
        else
        {
            repository.CreateSubdirectory(".git");
        }

        var output = Path.Combine(repository.CreateSubdirectory("data").FullName, "family.import.json");

        Assert.Equal(ExitCodes.Refused, Run(Family.Workbook().Save(), "--through", "2026-02", "--out", output));
        Assert.Contains("inside a git repository", _error.ToString(), StringComparison.Ordinal);
        Assert.False(File.Exists(output));
    }

    [Fact]
    public void A_file_that_cant_be_written_is_refused()
    {
        var output = Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}", "family.import.json"); // no such folder

        Assert.Equal(ExitCodes.Refused, Run(Family.Workbook().Save(), "--through", "2026-02", "--out", output, "--earner", "SALARIO A=Ana", "--earner", "SALARIO B=Luis"));
        Assert.Contains("Couldn't write", _error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void The_suffix_must_be_exactly_lowercase_as_the_ignore_rules_match_it()
    {
        Assert.Equal(ExitCodes.Refused, Run(Family.Workbook().Save(), "--through", "2026-02", "--out", Path.Combine(Path.GetTempPath(), $"x-{Guid.NewGuid():N}.IMPORT.JSON")));
        Assert.Contains("must end in", _error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_write_that_fails_leaves_no_partial_file()
    {
        var output = OutsideTheRepo();
        Directory.CreateDirectory(Partial(output)); // the temporary name can't be written

        Assert.Equal(ExitCodes.Refused, Run(Family.Workbook().Save(), "--through", "2026-02", "--out", output, "--earner", "SALARIO A=Ana", "--earner", "SALARIO B=Luis"));
        Assert.Contains("Couldn't write", _error.ToString(), StringComparison.Ordinal);
        Assert.False(File.Exists(output));
    }

    [Fact]
    public void A_write_blocked_by_a_file_in_use_is_refused()
    {
        var output = OutsideTheRepo();
        using var locked = new FileStream(Partial(output), FileMode.CreateNew, FileAccess.Write, FileShare.None); // another program has it open

        Assert.Equal(ExitCodes.Refused, Run(Family.Workbook().Save(), "--through", "2026-02", "--out", output, "--earner", "SALARIO A=Ana", "--earner", "SALARIO B=Luis"));
        Assert.Contains("Couldn't write", _error.ToString(), StringComparison.Ordinal);
        Assert.False(File.Exists(output));
    }

    [Fact]
    public void A_written_file_leaves_no_temporary_one()
    {
        var output = OutsideTheRepo();

        Assert.Equal(ExitCodes.Success, Run(Family.Workbook().Save(), "--through", "2026-02", "--out", output, "--earner", "SALARIO A=Ana", "--earner", "SALARIO B=Luis"));
        Assert.True(File.Exists(output));
        Assert.False(File.Exists(Partial(output)));
    }

    [Theory]
    [InlineData("shared")]      // a text cell pointing at shared text that isn't there
    [InlineData("noreference")] // a cell with no reference
    [InlineData("A99999999999")] // a row number too large
    [InlineData("12")]          // a reference with no column
    [InlineData("XFE1")]        // a column past XFD, the last a sheet can have
    [InlineData("ABCD1")]       // four letters
    public void A_malformed_workbook_is_refused_cleanly(string kind)
    {
        var book = Family.Workbook();
        book.Tab("ENERO")[("Z", 99)] = kind switch
        {
            "shared" => new TestWorkbook.SharedIndex("999"),
            "noreference" => new TestWorkbook.Malformed(null),
            _ => new TestWorkbook.Malformed(kind),
        };

        Assert.Equal(ExitCodes.Refused, Run(book.Save(), "--through", "2026-02", "--out", OutsideTheRepo()));
        Assert.Contains(kind switch
        {
            "shared" => "shared text 999, which isn't there",
            _ => "isn't a cell reference",
        }, _error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_file_that_cant_be_moved_into_place_leaves_no_partial_file()
    {
        var output = OutsideTheRepo();
        Directory.CreateDirectory(output); // a folder already has the name: the finished file can't be moved there

        Assert.Equal(ExitCodes.Refused, Run(Family.Workbook().Save(), "--through", "2026-02", "--out", output, "--earner", "SALARIO A=Ana", "--earner", "SALARIO B=Luis"));
        Assert.Contains("Couldn't write", _error.ToString(), StringComparison.Ordinal);
        Assert.False(File.Exists(Partial(output)));
    }

    [Fact]
    public void A_file_already_under_the_temporary_name_is_left_untouched()
    {
        var output = OutsideTheRepo();
        File.WriteAllText(Partial(output), "someone else's");

        Assert.Equal(ExitCodes.Refused, Run(Family.Workbook().Save(), "--through", "2026-02", "--out", output, "--earner", "SALARIO A=Ana", "--earner", "SALARIO B=Luis"));
        Assert.Equal("someone else's", File.ReadAllText(Partial(output)));
        Assert.False(File.Exists(output));
    }

    /// <summary>The temporary name: still ending in .import.json, so the ignore rule covers a leftover.</summary>
    private static string Partial(string output) => output[..^".import.json".Length] + ".partial.import.json";

    private static string OutsideTheRepo() => Path.Combine(Path.GetTempPath(), $"import-{Guid.NewGuid():N}.import.json");

    private int Run(params string[] args) => ImportCli.Run(args, _output, _error);
}
