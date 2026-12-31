namespace BudgetManager.Api.Hosting;

/// <summary>
/// The web app's side of the address (D28): its files, its page for every path outside /api, and the site's word for the
/// Android app (AndroidAppLinks).
/// </summary>
public static class WebApp
{
    /// <summary>
    /// Serves the web app's files (BudgetManager.Web) and, for any other path outside /api, its index.html, which
    /// routes in the browser; an unknown file gets 404. Public: a device needs the app before it can pair.
    /// Everything is mapped in one group, so every endpoint it creates (including the file server
    /// MapStaticAssets adds in Development) is public and carries the <see cref="Mark"/>, which tests use to
    /// tell them from the API's.
    /// </summary>
    public static WebApplication MapWebApp(this WebApplication app)
    {
        var web = app.MapGroup(string.Empty).AllowAnonymous().WithMetadata(Mark.Instance);

        // Fingerprinted files (_framework/…) are cached for good; the others (index.html, the service worker,
        // the manifest) are revalidated.
        web.MapStaticAssets();
        web.MapAndroidAppLinks();
        web.MapFallbackToFile("index.html", new StaticFileOptions
        {
            OnPrepareResponse = file => file.Context.Response.Headers.CacheControl = "no-cache",
        });

        // A path that looks like a file but isn't one (favicon.ico, an old asset): 404, not the app's page.
        // Listed files win over this catch-all; it answers through the status code pages (a problem body).
        web.Map("{**path:file}", http =>
        {
            http.Response.StatusCode = StatusCodes.Status404NotFound;
            return Task.CompletedTask;
        });
        return app;
    }

    /// <summary>Marks the endpoints that serve the web app rather than the API.</summary>
    internal sealed class Mark
    {
        internal static readonly Mark Instance = new();

        private Mark()
        {
        }
    }
}
