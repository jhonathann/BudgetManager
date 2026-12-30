using BudgetManager.Infrastructure.Auth;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace BudgetManager.Infrastructure;

/// <summary>Registers everything the API and the admin tool share, failing fast on missing configuration.</summary>
public static class ServiceRegistration
{
    public const string ConnectionStringName = "Budget";
    public const string PairingCodeKeySetting = "Auth:PairingCodeKey";

    /// <summary>Secret keys must be at least 256 bits.</summary>
    public const int MinimumKeyBytes = 32;

    public static IServiceCollection AddBudgetInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        // Development reads these from appsettings.Development.json. Production gets them from the
        // environment (ConnectionStrings__Budget, Auth__PairingCodeKey), never from a committed file.
        var connectionString = configuration.GetConnectionString(ConnectionStringName);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException($"The '{ConnectionStringName}' connection string is not configured.");
        }

        var hasher = new PairingCodeHasher(ReadKey(configuration, PairingCodeKeySetting));

        services.AddLogging();
        services.AddBudgetDatabase(connectionString);
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton(hasher);
        services.AddScoped<PairingService>();
        services.AddScoped<MemberAdministration>();
        services.AddScoped<DeviceSessions>();
        services.AddScoped<IdleDevices>();
        services.AddScoped<Categories.CategoryTree>();
        services.AddScoped<Budgeting.IncomeEntries>();
        services.AddScoped<Budgeting.Allocations>();
        services.AddScoped<Budgeting.MonthOverview>();
        services.AddScoped<Budgeting.YearSummary>();
        services.AddScoped<Movements.MovementLedger>();
        services.AddScoped<Wealth.WealthOverview>();
        services.AddScoped<Wealth.WealthAccounts>();
        services.AddScoped<Wealth.AccountEntries>();
        services.AddScoped<Wealth.SplitCalculations>();
        services.AddScoped<Import.HistoryImport>();
        services.AddScoped<Import.WealthImport>();
        services.AddScoped<DatabaseMigrations>();
        return services;
    }

    /// <summary>
    /// Reads a secret key: base64, at least 32 bytes. Fails with a message that names the setting but never
    /// shows its value.
    /// </summary>
    public static byte[] ReadKey(IConfiguration configuration, string setting)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var value = configuration[setting];
        byte[]? key = null;
        if (!string.IsNullOrWhiteSpace(value))
        {
            var buffer = new byte[value.Length];
            if (Convert.TryFromBase64String(value, buffer, out var written))
            {
                key = buffer[..written];
            }
        }

        if (key is null || key.Length < MinimumKeyBytes)
        {
            throw new InvalidOperationException(
                $"'{setting}' must be a base64 key of at least {MinimumKeyBytes} bytes " +
                "(generate one with: openssl rand -base64 32).");
        }

        return key;
    }
}
