using BudgetManager.Infrastructure;
using BudgetManager.Infrastructure.Auth;
using Microsoft.Extensions.Configuration;

namespace BudgetManager.Testing;

/// <summary>Configuration for tests. The key is made up and only used against throwaway databases.</summary>
public static class TestSettings
{
    public const string PairingCodeKey = "dGVzdC1vbmx5LXBhaXJpbmctY29kZS1rZXktMzItYnl0ZXM=";

    public const string AccessTokenKey = "dGVzdC1vbmx5LWFjY2Vzcy10b2tlbi1zaWduaW5nLWtleS0zMmI=";

    public static PairingCodeHasher Hasher { get; } = new(Convert.FromBase64String(PairingCodeKey));

    public static IConfiguration Configuration(string connectionString, string? pairingCodeKey = PairingCodeKey) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"ConnectionStrings:{ServiceRegistration.ConnectionStringName}"] = connectionString,
                [ServiceRegistration.PairingCodeKeySetting] = pairingCodeKey,
            })
            .Build();
}
