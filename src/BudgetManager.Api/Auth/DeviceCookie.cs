using BudgetManager.Domain.Members;

namespace BudgetManager.Api.Auth;

/// <summary>
/// Where a browser keeps its device token (D15): an HttpOnly cookie, so the page's scripts can never read it.
/// Only over HTTPS, never sent from another site (SameSite=Strict), and set by this host alone: the __Host-
/// prefix makes browsers refuse a copy set by a sibling subdomain, which could otherwise plant one that wins
/// over the real cookie. That prefix requires Path=/, so the browser sends it with every request here; only
/// sign-in reads it. It lasts as long as an unused device does (90 days), and each sign-in renews it.
/// </summary>
public static class DeviceCookie
{
    public const string Name = "__Host-budget-device";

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
        Path = "/",
        MaxAge = maxAge,
        IsEssential = true,
    };
}
