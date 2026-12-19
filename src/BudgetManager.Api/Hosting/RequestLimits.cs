using Microsoft.AspNetCore.Http.Metadata;

namespace BudgetManager.Api.Hosting;

/// <summary>
/// Request bodies are small JSON contracts, so anything over 64 KB is refused with a 413 problem before it is read
/// (Kestrel's default was 30 MB, and pairing is anonymous). An endpoint that one day takes uploads (the spreadsheet
/// import, #27) raises its own limit with <c>WithMetadata(new RequestSizeLimitAttribute(...))</c>: routing then
/// raises Kestrel's limit for it, and the check below uses it too.
/// </summary>
public static class RequestLimits
{
    public const long MaxBodyBytes = 64 * 1024;

    /// <summary>Kestrel enforces the limit while reading any body, chunked ones included.</summary>
    public static IWebHostBuilder UseBodyLimit(this IWebHostBuilder builder) =>
        builder.ConfigureKestrel(kestrel => kestrel.Limits.MaxRequestBodySize = MaxBodyBytes);

    /// <summary>A body that says up front it's too big is refused at once, as a problem with the usual headers.</summary>
    public static IApplicationBuilder UseBodyLimit(this IApplicationBuilder app) =>
        app.Use(async (http, next) =>
        {
            var limit = http.GetEndpoint()?.Metadata.GetMetadata<IRequestSizeLimitMetadata>() is { } own ? own.MaxRequestBodySize : MaxBodyBytes;
            if (http.Request.ContentLength > limit)
            {
                await TypedResults.Problem(statusCode: StatusCodes.Status413PayloadTooLarge).ExecuteAsync(http);
                return;
            }

            await next(http);
        });
}
