using System.Reflection;
using BudgetManager.Admin;
using static BudgetManager.Testing.ArchitectureRules;

namespace BudgetManager.Admin.Tests;

/// <summary>The admin tool's share of the D25 rules (the rest are in BudgetManager.Api.Tests).</summary>
public class ArchitectureTests
{
    private static readonly Assembly Admin = typeof(AdminCli).Assembly;

    [Fact]
    public void The_admin_tool_depends_only_on_infrastructure_contracts_and_domain() =>
        Assert.Empty(ProjectReferences(Admin).Except(["BudgetManager.Domain", "BudgetManager.Contracts", "BudgetManager.Infrastructure"]));

    [Fact]
    public void The_admin_tool_never_uses_the_database_directly()
    {
        // Commands (like the spreadsheet import, #27) call the same Infrastructure services as the API.
        Assert.Empty(DataAccessReferences(Admin));
        Assert.Empty(DbContextUses(Admin));
    }

    [Fact]
    public void Every_type_lives_in_a_feature_folder() =>
        Assert.Empty(TypesOutsideFeatureFolders(Admin, "BudgetManager.Admin.AdminCli", "BudgetManager.Admin.Program"));
}
