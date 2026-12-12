using BudgetManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BudgetManager.Infrastructure.Tests.Persistence;

// Changes an environment variable, so these tests must not run in parallel with each other.
[Collection(nameof(DesignTimeDbContextFactoryTests))]
public class DesignTimeDbContextFactoryTests
{
    private const string Variable = "BUDGET_CONNECTION_STRING";

    [Fact]
    public void Uses_the_local_database_by_default()
    {
        var previous = Environment.GetEnvironmentVariable(Variable);
        try
        {
            Environment.SetEnvironmentVariable(Variable, null);
            using var db = new DesignTimeDbContextFactory().CreateDbContext([]);

            Assert.Equal(BudgetDatabase.WithoutGss(DesignTimeDbContextFactory.LocalConnectionString), db.Database.GetConnectionString());
        }
        finally
        {
            Environment.SetEnvironmentVariable(Variable, previous);
        }
    }

    [Fact]
    public void Uses_the_environment_variable_when_set()
    {
        var previous = Environment.GetEnvironmentVariable(Variable);
        try
        {
            Environment.SetEnvironmentVariable(Variable, "Host=db.example;Database=test");
            using var db = new DesignTimeDbContextFactory().CreateDbContext([]);

            Assert.Equal(BudgetDatabase.WithoutGss("Host=db.example;Database=test"), db.Database.GetConnectionString());
        }
        finally
        {
            Environment.SetEnvironmentVariable(Variable, previous);
        }
    }
}
