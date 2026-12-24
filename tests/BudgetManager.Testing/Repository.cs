namespace BudgetManager.Testing;

/// <summary>The repository's files, for tests that read a source file (a page, a project file) rather than a build.</summary>
public static class Repository
{
    /// <summary>The folder holding <c>BudgetManager.slnx</c>, found from the test's build folder upwards.</summary>
    public static string Root { get; } = FindRoot();

    private static string FindRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(directory!.FullName, "BudgetManager.slnx")))
        {
            directory = directory.Parent;
        }

        return directory.FullName;
    }
}
