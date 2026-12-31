namespace BudgetManager.Api.Hosting;

/// <summary>
/// The site's word that Teddy may open its pairing links (#122): Android asks for this file when it installs or updates
/// the app, and only then opens the links in it instead of the browser. It names the app and the certificate of its
/// release key (both public, D33), so no other app, nor a Teddy signed with another key, gets them. Which links is the
/// app's to say (PairingLinkActivity): only the pairing one.
/// </summary>
internal static class AndroidAppLinks
{
    private const string Path = "/.well-known/assetlinks.json";

    private const string Statement = """
        [{
          "relation": ["delegate_permission/common.handle_all_urls"],
          "target": {
            "namespace": "android_app",
            "package_name": "com.jhonathann.budget",
            "sha256_cert_fingerprints": ["C4:31:ED:1B:90:27:BD:EB:DD:C9:8B:96:97:C6:02:4E:22:D8:B0:71:C6:68:AA:1D:3C:39:2E:CD:17:FD:92:15"]
          }
        }]
        """;

    // Written as the file it stands for, not by an API handler (WebApp.Mark). Not one of the web app's own files: the
    // browser never asks for it, and its service worker would keep a copy.
    public static void MapAndroidAppLinks(this IEndpointRouteBuilder web) => web.MapGet(Path, http =>
    {
        http.Response.ContentType = "application/json";
        return http.Response.WriteAsync(Statement, http.RequestAborted);
    });
}
