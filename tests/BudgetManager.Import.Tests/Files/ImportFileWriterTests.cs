using BudgetManager.Import.Files;

namespace BudgetManager.Import.Tests.Files;

/// <summary>The import file's place (D30); the commands' tests cover the rest.</summary>
public class ImportFileWriterTests
{
    [Fact]
    public void Saving_checks_the_place_itself_so_no_caller_can_skip_it()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var path = Path.Combine(Path.GetTempPath(), $"import-{Guid.NewGuid():N}.json"); // without the ignored ending

        Assert.Equal(ExitCodes.Refused, ImportFileWriter.Save("made up", path, output, error));
        Assert.Contains("must end in \".import.json\"", error.ToString(), StringComparison.Ordinal);
        Assert.False(File.Exists(path));
    }
}
