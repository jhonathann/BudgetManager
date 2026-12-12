using BudgetManager.Infrastructure.Auth;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace BudgetManager.Infrastructure.Tests;

public class ServiceRegistrationTests
{
    private const string AnyDatabase = "Host=localhost;Database=none";

    [Fact]
    public void Registers_the_database_and_the_auth_services()
    {
        using var provider = new ServiceCollection()
            .AddBudgetInfrastructure(TestSettings.Configuration(AnyDatabase))
            .BuildServiceProvider();
        using var scope = provider.CreateScope();

        Assert.NotNull(scope.ServiceProvider.GetRequiredService<BudgetDbContext>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<PairingService>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<MemberAdministration>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<DeviceSessions>());
        Assert.Same(TimeProvider.System, provider.GetRequiredService<TimeProvider>());
    }

    [Fact]
    public void A_time_provider_registered_first_is_kept()
    {
        var fake = new FakeTimeProvider();
        using var provider = new ServiceCollection()
            .AddSingleton<TimeProvider>(fake)
            .AddBudgetInfrastructure(TestSettings.Configuration(AnyDatabase))
            .BuildServiceProvider();

        Assert.Same(fake, provider.GetRequiredService<TimeProvider>());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void A_connection_string_is_required(string connectionString)
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            new ServiceCollection().AddBudgetInfrastructure(TestSettings.Configuration(connectionString)));

        Assert.Contains("'Budget' connection string", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]                       // missing
    [InlineData("   ")]                      // blank
    [InlineData("not base64!")]              // not base64
    [InlineData("c2hvcnQta2V5")]             // base64, but only 9 bytes
    public void A_valid_pairing_code_key_is_required(string? key)
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            new ServiceCollection().AddBudgetInfrastructure(TestSettings.Configuration(AnyDatabase, key)));

        Assert.Contains("Auth:PairingCodeKey", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Keys_are_read_from_base64_and_errors_name_the_setting_without_its_value()
    {
        var configuration = TestSettings.Configuration(AnyDatabase);
        Assert.Equal(Convert.FromBase64String(TestSettings.PairingCodeKey), ServiceRegistration.ReadKey(configuration, ServiceRegistration.PairingCodeKeySetting));

        var error = Assert.Throws<InvalidOperationException>(() => ServiceRegistration.ReadKey(configuration, "Auth:Missing"));
        Assert.Contains("'Auth:Missing'", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(TestSettings.PairingCodeKey, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Reading_a_key_requires_configuration() =>
        Assert.Throws<ArgumentNullException>(() => ServiceRegistration.ReadKey(null!, "Auth:Any"));

    [Fact]
    public void Configuration_is_required() =>
        Assert.Throws<ArgumentNullException>(() => new ServiceCollection().AddBudgetInfrastructure(null!));
}
