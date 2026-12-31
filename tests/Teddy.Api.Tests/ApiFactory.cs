using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Teddy.Infrastructure;

namespace Teddy.Api.Tests;

/// <summary>
/// Runs the real API in memory, pointed at the given database and pairing code key. The browser tests' LiveApp gives
/// the API the same settings: change both when the API needs a new one.
/// </summary>
public sealed class ApiFactory(
    string connectionString,
    string pairingCodeKey = TestSettings.PairingCodeKey,
    string accessTokenKey = TestSettings.AccessTokenKey) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // The web app's files come from the build, not a published folder, in every environment the tests use
        // (Development does this by itself; the Production tests need it too).
        builder.UseStaticWebAssets();
        builder.UseSetting($"ConnectionStrings:{ServiceRegistration.ConnectionStringName}", connectionString);
        builder.UseSetting(ServiceRegistration.PairingCodeKeySetting, pairingCodeKey);
        builder.UseSetting(Teddy.Api.Auth.Authentication.AccessTokenKeySetting, accessTokenKey);
    }
}
