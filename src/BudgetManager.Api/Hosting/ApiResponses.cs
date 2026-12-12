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
}
