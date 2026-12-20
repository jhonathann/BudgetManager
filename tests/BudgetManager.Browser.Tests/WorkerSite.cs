using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;

namespace BudgetManager.Browser.Tests;

/// <summary>
/// A small site with the published offline worker (#58), as it ships, and a manifest of its files with their real
/// hashes, as the build writes it: a page, the script that registers the worker, one more script, and the worker
/// itself (listed, but never kept for offline use, as in the app). Served over plain HTTP on 127.0.0.1, which a browser
/// trusts for a service worker without a certificate.
/// </summary>
public sealed class WorkerSite : IAsyncDisposable
{
    public const string Page = """
        <!DOCTYPE html>
        <html lang="es"><head><meta charset="utf-8"><title>Publicada</title></head>
        <body><h1>Publicada</h1><script src="register.js"></script></body></html>
        """;

    public const string Script = "export const origin = 'publicado';";

    private readonly DirectoryInfo _folder;
    private readonly WebApplication _server;

    private WorkerSite(DirectoryInfo folder, WebApplication server) => (_folder, _server) = (folder, server);

    public string Address { get; private set; } = string.Empty;

    public static async Task<WorkerSite> StartAsync()
    {
        var folder = Directory.CreateTempSubdirectory("budget-worker-");
        Dictionary<string, string> files = new()
        {
            ["index.html"] = Page,
            ["register.js"] = "navigator.serviceWorker.register('service-worker.js');",
            ["app.js"] = Script,
        };
        foreach (var (name, text) in files)
        {
            await File.WriteAllTextAsync(Path.Combine(folder.FullName, name), text);
        }

        var worker = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Worker", "service-worker.js"));
        await File.WriteAllTextAsync(Path.Combine(folder.FullName, "service-worker.js"), worker);
        files["service-worker.js"] = worker;
        var assets = string.Join(",", files.Select(f => $$"""{ "hash": "sha256-{{Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(f.Value)))}}", "url": "{{f.Key}}" }"""));
        await File.WriteAllTextAsync(
            Path.Combine(folder.FullName, "service-worker-assets.js"),
            $$"""self.assetsManifest = { "version": "{{Guid.NewGuid():N}}", "assets": [{{assets}}] };""");

        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseKestrel(kestrel => kestrel.Listen(IPAddress.Loopback, 0));
        var server = builder.Build();
        server.UseFileServer(new FileServerOptions { FileProvider = new PhysicalFileProvider(folder.FullName) });
        var site = new WorkerSite(folder, server);
        try
        {
            await server.StartAsync();
            site.Address = server.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            return site;
        }
        catch
        {
            await site.DisposeAsync();
            throw;
        }
    }

    /// <summary>Changes a file the site serves, as a server that no longer serves the published version would.</summary>
    public Task ServeAsync(string name, string text) => File.WriteAllTextAsync(Path.Combine(_folder.FullName, name), text);

    /// <summary>Stops the site: the browser is offline as far as it's concerned.</summary>
    public Task StopAsync() => _server.StopAsync();

    public async ValueTask DisposeAsync()
    {
        await _server.DisposeAsync();
        _folder.Delete(recursive: true);
    }
}
