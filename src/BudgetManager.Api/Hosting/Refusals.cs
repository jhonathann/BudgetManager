using BudgetManager.Domain.Refusals;
using Microsoft.AspNetCore.Mvc;

namespace BudgetManager.Api.Hosting;

/// <summary>
/// Turns the services' refusals (D25) into problem responses, in one place, so endpoints have no try/catch and
/// their typed results list only what they return when all goes well: not found → 404, conflict → 409 (the
/// message as the title), an invalid value → 400 with the message under its field, like a validation problem.
/// Anything else still fails as before (500, no details outside Development).
/// </summary>
public static class Refusals
{
    public static IApplicationBuilder UseRefusals(this IApplicationBuilder app) =>
        app.Use(async (http, next) =>
        {
            try
            {
                await next(http);
            }
            catch (RefusalException refusal) // services refuse before anything is written
            {
                var problem = Problem(refusal);
                http.Response.StatusCode = problem.Status!.Value;
                await http.RequestServices.GetRequiredService<IProblemDetailsService>()
                    .WriteAsync(new ProblemDetailsContext { HttpContext = http, ProblemDetails = problem });
            }
        });

    internal static ProblemDetails Problem(RefusalException refusal) => refusal switch
    {
        InvalidValueException invalid => new HttpValidationProblemDetails(new Dictionary<string, string[]> { [invalid.Field] = [invalid.Message] })
        {
            Status = StatusCodes.Status400BadRequest,
        },
        NotFoundException => new ProblemDetails { Title = refusal.Message, Status = StatusCodes.Status404NotFound },
        _ => new ProblemDetails { Title = refusal.Message, Status = StatusCodes.Status409Conflict },
    };
}
