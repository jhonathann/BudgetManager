using BudgetManager.Infrastructure.Auth;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace BudgetManager.Infrastructure;

/// <summary>Registers everything the API and the admin tool share, failing fast on missing configuration.</summary>
public static class ServiceRegistration
{
    public const string ConnectionStringName = "Budget";
    public const string PairingCodeKeySetting = "Auth:PairingCodeKey";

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

        var hasher = new PairingCodeHasher(ReadPairingCodeKey(configuration));

        services.AddBudgetDatabase(connectionString);
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton(hasher);
        services.AddScoped<PairingService>();
        services.AddScoped<MemberAdministration>();
        return services;
    }

    private static byte[] ReadPairingCodeKey(IConfiguration configuration)
    {
        var value = configuration[PairingCodeKeySetting];
        byte[]? key = null;
        if (!string.IsNullOrWhiteSpace(value))
        {
            var buffer = new byte[value.Length];
            if (Convert.TryFromBase64String(value, buffer, out var written))
            {
                key = buffer[..written];
            }
        }

        if (key is null || key.Length < PairingCodeHasher.MinimumKeyBytes)
        {
            throw new InvalidOperationException(
                $"'{PairingCodeKeySetting}' must be a base64 key of at least {PairingCodeHasher.MinimumKeyBytes} bytes " +
                "(generate one with: openssl rand -base64 32).");
        }

        return key;
    }
}
