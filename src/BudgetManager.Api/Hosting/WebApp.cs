using Microsoft.AspNetCore.Http.HttpResults;

namespace BudgetManager.Api.Hosting;

/// <summary>
/// The web app's side of the address (D28): its files, and its page for every path that isn't the API's.
/// </summary>
public static class WebApp
{
    /// <summary>
    /// Serves the web app's files (BudgetManager.Web) and, for any other path outside /api, its index.html, which
    /// routes in the browser. Public: a device needs the app before it can pair. Everything is mapped in one
    /// group, so every endpoint it creates (including the file server MapStaticAssets adds in Development) is
    /// public and carries the <see cref="WebAppEndpoint"/> mark, which tests use to tell them from the API's.
    /// </summary>
    public static WebApplication MapWebApp(this WebApplication app)
    {
        var web = app.MapGroup(string.Empty).AllowAnonymous().WithMetadata(WebAppEndpoint.Instance);

        // Fingerprinted files (_framework/…) are cached for good; the others (index.html, the service worker,
        // the manifest) are revalidated, so a new version is picked up on the next load (D13).
        web.MapStaticAssets();
        web.MapFallbackToFile("index.html", new StaticFileOptions
        {
            OnPrepareResponse = file => file.Context.Response.Headers.CacheControl = "no-cache",
        });
        return app;
    }

    /// <summary>
    /// Unknown /api paths get the API's 404 problem, never the web app's page: a client reading JSON must not get
    /// HTML. It matches after every real API route, whatever the method.
    /// </summary>
    public static RouteGroupBuilder MapApiNotFound(this RouteGroupBuilder api)
    {
        api.Map("{**path}", NotFound).AllowAnonymous();
        return api;
    }

    private static NotFound NotFound() => TypedResults.NotFound();
}

/// <summary>Marks the endpoints that serve the web app rather than the API.</summary>
public sealed class WebAppEndpoint
{
    internal static readonly WebAppEndpoint Instance = new();

    private WebAppEndpoint()
    {
    }
}
