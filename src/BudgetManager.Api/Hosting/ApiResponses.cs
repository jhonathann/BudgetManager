using Microsoft.AspNetCore.Http.HttpResults;

namespace BudgetManager.Api.Hosting;

public static class ApiResponses
{
    /// <summary>
    /// Marks every response under /api "Cache-Control: no-store", errors included: they carry secrets (device
    /// tokens, pairing codes) or a family's financial data, on phones and laptops that may be shared (D28).
    /// </summary>
    public static IApplicationBuilder UseNoStoreForApi(this IApplicationBuilder app) =>
        app.Use((http, next) =>
        {
            if (http.Request.Path.StartsWithSegments("/api"))
            {
                http.Response.Headers.CacheControl = "no-store";
            }

            return next(http);
        });

    /// <summary>
    /// Unknown /api paths get the API's 404 problem, never the web app's page: a client reading JSON must not get
    /// HTML. It matches after every real API route; a known path with the wrong method gets 404 too (D28).
    /// </summary>
    public static RouteGroupBuilder MapApiNotFound(this RouteGroupBuilder api)
    {
        api.Map("{**path}", NotFound).AllowAnonymous();
        return api;
    }

    private static NotFound NotFound() => TypedResults.NotFound();
}
