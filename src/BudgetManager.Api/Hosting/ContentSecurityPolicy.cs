namespace BudgetManager.Api.Hosting;

/// <summary>
/// The browser security policy (CSP) on every response (D28). Only this origin's files run, with no inline
/// scripts (index.html has none; a test checks). WebAssembly needs 'wasm-unsafe-eval'; MudBlazor sets inline
/// styles, so styles allow 'unsafe-inline'. Nothing is loaded from another site, and no site may frame the app.
/// </summary>
public static class ContentSecurityPolicy
{
    public const string Policy =
        "default-src 'self'; script-src 'self' 'wasm-unsafe-eval'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; " +
        "font-src 'self'; connect-src 'self'; manifest-src 'self'; worker-src 'self'; object-src 'none'; base-uri 'self'; " +
        "form-action 'self'; frame-ancestors 'none'";

    public static IApplicationBuilder UseContentSecurityPolicy(this IApplicationBuilder app) =>
        app.Use((http, next) =>
        {
            http.Response.Headers.ContentSecurityPolicy = Policy;
            return next(http);
        });
}
