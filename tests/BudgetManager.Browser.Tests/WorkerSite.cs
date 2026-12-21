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
/// hashes, as the build writes it: a page, the script that registers the worker, and one file of each kind the app
/// publishes and the worker keeps (made up: a script, styles, WebAssembly, an image, a font, the manifest, data), plus the globalization data of other languages, which it never keeps (as in the app).
/// Served over plain HTTP on 127.0.0.1, which a browser trusts for a service worker without a certificate.
/// </summary>
public sealed class WorkerSite : IAsyncDisposable
{
    public const string Page = """
        <!DOCTYPE html>
        <html lang="es"><head><meta charset="utf-8"><title>Publicada</title></head>
        <body><h1>Publicada</h1><script src="register.js"></script></body></html>
        """;

    public const string Script = "export const origin = 'publicado';";

    /// <summary>The kept files that aren't the page or a script, and the content type the worker must serve each with.</summary>
    public static readonly IReadOnlyDictionary<string, string> Kept = new Dictionary<string, string>
    {
        ["/app.js"] = "text/javascript; charset=utf-8",
        ["/style.css"] = "text/css; charset=utf-8",
        ["/module.wasm"] = "application/wasm",
        ["/icon.png"] = "image/png",
        ["/font.woff2"] = "font/woff2",
        ["/manifest.webmanifest"] = "application/manifest+json; charset=utf-8",
        ["/_framework/icudt_EFIGS.test.dat"] = "application/octet-stream",
    };

    /// <summary>A published file the worker never keeps: another language's globalization data.</summary>
    public const string NotKept = "/_framework/icudt_CJK.test.dat";

    private readonly DirectoryInfo _folder;
    private readonly WebApplication _server;

    private WorkerSite(DirectoryInfo folder, WebApplication server) => (_folder, _server) = (folder, server);

    public string Address { get; private set; } = string.Empty;

    public static async Task<WorkerSite> StartAsync()
    {
        var folder = Directory.CreateTempSubdirectory("budget-worker-");
        Dictionary<string, byte[]> files = new()
        {
            ["index.html"] = Encoding.UTF8.GetBytes(Page),
            ["register.js"] = Encoding.UTF8.GetBytes("navigator.serviceWorker.register('service-worker.js');"),
            ["app.js"] = Encoding.UTF8.GetBytes(Script),
            ["style.css"] = Encoding.UTF8.GetBytes("h1 { color: green; }"),
            ["module.wasm"] = [0x00, 0x61, 0x73, 0x6D, 0x01, 0x00, 0x00, 0x00], // the smallest valid WebAssembly module
            ["icon.png"] = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A],
            ["font.woff2"] = "wOF2"u8.ToArray(),
            ["manifest.webmanifest"] = Encoding.UTF8.GetBytes("""{ "name": "Prueba" }"""),
            ["_framework/icudt_EFIGS.test.dat"] = [1, 2, 3],
            ["_framework/icudt_CJK.test.dat"] = [4, 5, 6],
        };
        foreach (var (name, bytes) in files)
        {
            var path = Path.Combine(folder.FullName, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllBytesAsync(path, bytes);
        }

        var assets = string.Join(",", files.Select(f => $$"""{ "hash": "sha256-{{Convert.ToBase64String(SHA256.HashData(f.Value))}}", "url": "{{f.Key}}" }"""));
        await File.WriteAllTextAsync(
            Path.Combine(folder.FullName, "service-worker-assets.js"),
            $$"""self.assetsManifest = { "version": "{{Guid.NewGuid():N}}", "assets": [{{assets}}] };""");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Worker", "service-worker.js"), Path.Combine(folder.FullName, "service-worker.js"));

        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseKestrel(kestrel => kestrel.Listen(IPAddress.Loopback, 0));
        var server = builder.Build();
        server.UseFileServer(new FileServerOptions
        {
            FileProvider = new PhysicalFileProvider(folder.FullName),
            StaticFileOptions = { ServeUnknownFileTypes = true }, // .dat
        });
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
