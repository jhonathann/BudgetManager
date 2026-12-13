using BudgetManager.Domain.Members;

namespace BudgetManager.Api.Auth;

/// <summary>
/// Where a browser keeps its device token (D15): an HttpOnly cookie, so the page's scripts can never read it.
/// Sent only to /api/auth (sign-in), only over HTTPS, and never from another site (SameSite=Strict). It lasts
/// as long as an unused device does (90 days); each sign-in renews it. Sign-in also needs a JSON body, so a
/// form on another site can't post to it.
/// </summary>
public static class DeviceCookie
{
    /// <summary>The __Secure- prefix makes browsers refuse it unless it is set over HTTPS with Secure.</summary>
    public const string Name = "__Secure-budget-device";

    public const string Path = "/api/auth";

    public static string? Read(HttpRequest request) => request.Cookies[Name];

    public static void Write(HttpResponse response, string deviceToken) =>
        response.Cookies.Append(Name, deviceToken, Options(Device.IdleLimit));

    public static void Delete(HttpResponse response) => response.Cookies.Delete(Name, Options(maxAge: null));

    // Secure always, whatever the request's scheme: behind Caddy the scheme comes from a forwarded header, and
    // the cookie mustn't depend on it.
    private static CookieOptions Options(TimeSpan? maxAge) => new()
    {
        HttpOnly = true,
        Secure = true,
        SameSite = SameSiteMode.Strict,
        Path = Path,
        MaxAge = maxAge,
        IsEssential = true,
    };
}
