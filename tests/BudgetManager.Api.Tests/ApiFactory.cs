using BudgetManager.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BudgetManager.Api.Tests;

/// <summary>Runs the real API in memory, pointed at the given database and pairing code key.</summary>
public sealed class ApiFactory(string connectionString, string pairingCodeKey = TestSettings.PairingCodeKey) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting($"ConnectionStrings:{ServiceRegistration.ConnectionStringName}", connectionString);
        builder.UseSetting(ServiceRegistration.PairingCodeKeySetting, pairingCodeKey);
    }
}
