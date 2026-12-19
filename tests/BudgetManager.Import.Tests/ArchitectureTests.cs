using System.Reflection;
using static BudgetManager.Testing.ArchitectureRules;

namespace BudgetManager.Import.Tests;

/// <summary>The import reader's share of the D25 rules: a local tool that sees only the contracts and the rules.</summary>
public class ArchitectureTests
{
    private static readonly Assembly Import = typeof(ImportCli).Assembly;

    [Fact]
    public void The_reader_depends_only_on_contracts_and_domain() =>
        Assert.Empty(ProjectReferences(Import).Except(["BudgetManager.Domain", "BudgetManager.Contracts"]));

    [Fact]
    public void The_reader_never_touches_a_database() => Assert.Empty(DataAccessReferences(Import)); // the admin tool applies the file (D30)

    [Fact]
    public void Every_type_lives_in_a_feature_folder() =>
        Assert.Empty(TypesOutsideFeatureFolders(Import, "BudgetManager.Import.ImportCli", "BudgetManager.Import.Program"));
}
