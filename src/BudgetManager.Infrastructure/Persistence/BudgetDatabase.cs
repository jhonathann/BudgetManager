using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BudgetManager.Infrastructure.Persistence;

/// <summary>The one place that decides how the database is configured, for the app, tooling and tests.</summary>
public static class BudgetDatabase
{
    public static void Configure(DbContextOptionsBuilder options, string connectionString)
    {
        ArgumentNullException.ThrowIfNull(options);

        options
            .UseNpgsql(connectionString)
            .UseSnakeCaseNamingConvention();
    }

    public static DbContextOptions<BudgetDbContext> CreateOptions(string connectionString)
    {
        var builder = new DbContextOptionsBuilder<BudgetDbContext>();
        Configure(builder, connectionString);
        return builder.Options;
    }

    public static IServiceCollection AddBudgetDatabase(this IServiceCollection services, string connectionString) =>
        services.AddDbContext<BudgetDbContext>(options => Configure(options, connectionString));
}
