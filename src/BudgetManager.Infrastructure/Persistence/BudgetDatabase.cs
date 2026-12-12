using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace BudgetManager.Infrastructure.Persistence;

/// <summary>The one place that decides how the database is configured, for the app, tooling and tests.</summary>
public static class BudgetDatabase
{
    public static void Configure(DbContextOptionsBuilder options, string connectionString)
    {
        ArgumentNullException.ThrowIfNull(options);

        options
            .UseNpgsql(WithoutGss(connectionString))
            .UseSnakeCaseNamingConvention();
    }

    /// <summary>
    /// GSS (Kerberos) encryption is never used here: the database is reached with a password over the internal
    /// network. Without this, Npgsql looks for the Kerberos library on every connection, and the production
    /// image (which doesn't have it) logs an error each time.
    /// </summary>
    internal static string WithoutGss(string connectionString) =>
        new NpgsqlConnectionStringBuilder(connectionString) { GssEncryptionMode = GssEncryptionMode.Disable }.ConnectionString;

    public static DbContextOptions<BudgetDbContext> CreateOptions(string connectionString)
    {
        var builder = new DbContextOptionsBuilder<BudgetDbContext>();
        Configure(builder, connectionString);
        return builder.Options;
    }

    public static IServiceCollection AddBudgetDatabase(this IServiceCollection services, string connectionString) =>
        services.AddDbContext<BudgetDbContext>(options => Configure(options, connectionString));
}
