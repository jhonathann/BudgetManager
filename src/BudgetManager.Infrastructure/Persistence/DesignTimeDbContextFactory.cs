using Microsoft.EntityFrameworkCore.Design;

namespace BudgetManager.Infrastructure.Persistence;

/// <summary>
/// Used by the <c>dotnet ef</c> tool (migrations). Connects to the local development database unless
/// <c>BUDGET_CONNECTION_STRING</c> is set.
/// </summary>
public class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<BudgetDbContext>
{
    public const string LocalConnectionString =
        "Host=localhost;Port=5433;Database=budgetmanager;Username=budget;Password=budget_dev";

    public BudgetDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("BUDGET_CONNECTION_STRING");
        return new BudgetDbContext(BudgetDatabase.CreateOptions(
            string.IsNullOrWhiteSpace(connectionString) ? LocalConnectionString : connectionString));
    }
}
