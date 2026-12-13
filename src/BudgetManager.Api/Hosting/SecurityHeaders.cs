namespace BudgetManager.Api.Hosting;

/// <summary>
/// The browser security headers on every response (D28). Caddy adds the transport ones (HSTS, nosniff,
/// referrer); these travel with the app, so development and the tests carry them too.
/// </summary>
public static class SecurityHeaders
{
    /// <summary>
    /// Only this origin's files run, with no inline scripts (index.html has none; a test checks). WebAssembly
    /// needs 'wasm-unsafe-eval'; MudBlazor sets inline styles, so styles allow 'unsafe-inline'. Nothing is
    /// loaded from another site, and no site may frame the app.
    /// </summary>
    public const string ContentSecurityPolicy =
        "default-src 'self'; script-src 'self' 'wasm-unsafe-eval'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; " +
        "font-src 'self'; connect-src 'self'; manifest-src 'self'; worker-src 'self'; object-src 'none'; base-uri 'self'; " +
        "form-action 'self'; frame-ancestors 'none'";

    /// <summary>A page that opens the app (or that the app opens) gets no handle to it.</summary>
    public const string CrossOriginOpenerPolicy = "same-origin";

    /// <summary>Device features the app doesn't use stay off; pairing QR codes are scanned by the phone's own camera app.</summary>
    public const string PermissionsPolicy = "camera=(), microphone=(), geolocation=(), payment=(), usb=()";

    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app) =>
        app.Use((http, next) =>
        {
            var headers = http.Response.Headers;
            headers.ContentSecurityPolicy = ContentSecurityPolicy;
            headers["Cross-Origin-Opener-Policy"] = CrossOriginOpenerPolicy;
            headers["Permissions-Policy"] = PermissionsPolicy;
            return next(http);
        });
}
