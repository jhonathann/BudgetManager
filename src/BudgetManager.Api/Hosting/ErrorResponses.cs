using BudgetManager.Domain.Refusals;
using Microsoft.AspNetCore.Mvc;

namespace BudgetManager.Api.Hosting;

/// <summary>
/// Every error is a problem document (D25), written here, once:
/// <list type="bullet">
/// <item>The services' refusals: not found → 404, conflict → 409 (the message as the title, and under its field
/// when it names one), an invalid value → 400 with the message under its field. Endpoints have no try/catch, and
/// their typed results list only what they return when all goes well.</item>
/// <item>Anything else (the database down, a bug) → a 500 with no details, logged. In Development it is passed
/// on instead, so the developer error page shows it.</item>
/// </list>
/// A small middleware, not ASP.NET's exception handler, which would clear the security and no-store headers
/// already set on the response. A problem is written as JSON whatever the request's Accept header says.
/// </summary>
public static partial class ErrorResponses
{
    public static IApplicationBuilder UseErrorResponses(this IApplicationBuilder app, IHostEnvironment environment) =>
        app.Use(async (http, next) =>
        {
            try
            {
                await next(http);
            }
            catch (RefusalException refusal) when (!http.Response.HasStarted)
            {
                await TypedResults.Problem(Problem(refusal)).ExecuteAsync(http);
            }
            catch (Exception error) when (!environment.IsDevelopment() && !http.Response.HasStarted && !http.RequestAborted.IsCancellationRequested)
            {
                LogFailed(http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(ErrorResponses).FullName!), error, http.Request.Method, http.Request.Path);
                await TypedResults.Problem(statusCode: StatusCodes.Status500InternalServerError).ExecuteAsync(http);
            }
        });

    private static ProblemDetails Problem(RefusalException refusal)
    {
        if (refusal is InvalidValueException invalid)
        {
            return Fields(invalid.Field, refusal.Message, StatusCodes.Status400BadRequest, title: null);
        }

        if (refusal is ConflictException { Field: { } field })
        {
            return Fields(field, refusal.Message, StatusCodes.Status409Conflict, title: refusal.Message);
        }

        var status = refusal is NotFoundException ? StatusCodes.Status404NotFound : StatusCodes.Status409Conflict;
        return new ProblemDetails { Title = refusal.Message, Status = status };
    }

    /// <summary>A problem with the message under the request field it is about, so a form can show it there.</summary>
    private static HttpValidationProblemDetails Fields(string field, string message, int status, string? title)
    {
        var problem = new HttpValidationProblemDetails(new Dictionary<string, string[]> { [field] = [message] }) { Status = status };
        if (title is not null)
        {
            problem.Title = title;
        }

        return problem;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "{Method} {Path} failed.")]
    private static partial void LogFailed(ILogger logger, Exception error, string method, PathString path);
}
