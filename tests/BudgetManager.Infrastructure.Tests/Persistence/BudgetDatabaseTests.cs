using BudgetManager.Infrastructure.Persistence;
using Npgsql;

namespace BudgetManager.Infrastructure.Tests.Persistence;

public class BudgetDatabaseTests
{
    [Fact]
    public void Connections_never_try_GSS_and_keep_everything_else()
    {
        var normalized = new NpgsqlConnectionStringBuilder(BudgetDatabase.WithoutGss("Host=db;Database=budget;Username=budget;Password=made-up"));

        Assert.Equal(GssEncryptionMode.Disable, normalized.GssEncryptionMode);
        Assert.Equal(("db", "budget", "budget", "made-up"), (normalized.Host, normalized.Database, normalized.Username, normalized.Password));
    }
}
