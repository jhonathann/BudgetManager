using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using BudgetManager.Infrastructure;
using BudgetManager.Infrastructure.Auth;
using BudgetManager.Infrastructure.Categories;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BudgetManager.Browser.Tests;

/// <summary>
/// The real app for a browser (D31): the API serving the web app over HTTPS on a free local port (a Secure cookie
/// needs it, D15), with its own database. The certificate is made up for the test; the browser is told to accept it.
/// </summary>
public sealed class LiveApp : WebApplicationFactory<Program>
{
    private readonly string _connectionString;
    private readonly X509Certificate2 _certificate = Certificate();

    private LiveApp(string connectionString)
    {
        _connectionString = connectionString;
        UseKestrel(kestrel => kestrel.Listen(IPAddress.Loopback, 0, listen => listen.UseHttps(_certificate)));
    }

    /// <summary>Where the browser opens the app, e.g. https://127.0.0.1:53211.</summary>
    public string Address { get; private set; } = string.Empty;

    /// <summary>The app's database, for setting up and checking what the browser did.</summary>
    public string ConnectionString => _connectionString;

    /// <summary>Starts the app on a fresh database.</summary>
    public static async Task<LiveApp> StartAsync(PostgresFixture postgres)
    {
        ArgumentNullException.ThrowIfNull(postgres);
        var app = new LiveApp(await postgres.CreateDatabaseAsync());
        app.StartServer();
        app.Address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        return app;
    }

    /// <summary>Creates the first admin, as the admin tool does on the server, and returns their pairing code.</summary>
    public async Task<string> BootstrapAdminAsync(string name)
    {
        await using var scope = Services.CreateAsyncScope();
        return (await scope.ServiceProvider.GetRequiredService<MemberAdministration>().BootstrapAdminAsync(name, CancellationToken.None)).Code;
    }

    /// <summary>Revokes the only device, as an admin does from another device (Familia).</summary>
    public async Task RevokeOnlyDeviceAsync()
    {
        await using var scope = Services.CreateAsyncScope();
        await using var db = Db();
        var device = await db.Devices.AsNoTracking().SingleAsync();
        await scope.ServiceProvider.GetRequiredService<MemberAdministration>().RevokeDeviceAsync(device.Id, device.MemberId, actingDeviceId: null, CancellationToken.None);
    }

    /// <summary>Adds a category, as someone does from another device.</summary>
    public async Task AddCategoryAsync(string name)
    {
        await using var scope = Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<CategoryTree>().AddCategoryAsync(name, 0m, CancellationToken.None);
    }

    /// <summary>A new context on the app's database.</summary>
    public BudgetDbContext Db() => new(BudgetDatabase.CreateOptions(_connectionString));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // The web app's files come from the build, as in the API tests.
        builder.UseStaticWebAssets();
        builder.UseSetting($"ConnectionStrings:{ServiceRegistration.ConnectionStringName}", _connectionString);
        builder.UseSetting(ServiceRegistration.PairingCodeKeySetting, TestSettings.PairingCodeKey);
        builder.UseSetting(BudgetManager.Api.Auth.Authentication.AccessTokenKeySetting, TestSettings.AccessTokenKey);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            _certificate.Dispose();
        }
    }

    /// <summary>A self-signed certificate for 127.0.0.1, valid today only.</summary>
    private static X509Certificate2 Certificate()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var names = new SubjectAlternativeNameBuilder();
        names.AddIpAddress(IPAddress.Loopback);
        names.AddDnsName("localhost");
        request.CertificateExtensions.Add(names.Build());
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));

        // Through PKCS #12, so the private key is usable by the TLS stack on every platform.
        return X509CertificateLoader.LoadPkcs12(certificate.Export(X509ContentType.Pkcs12), password: null);
    }
}
