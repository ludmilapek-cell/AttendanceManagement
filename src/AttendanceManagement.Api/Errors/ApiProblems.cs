using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;

namespace AttendanceManagement.Api.Errors;

/// <summary>RFC 9457 problem responses with a stable, machine-readable <c>code</c> extension.</summary>
internal static class ApiProblems
{
    public static IResult Problem(int status, string code, string title, string? detail = null, IDictionary<string, object?>? extra = null)
    {
        var extensions = new Dictionary<string, object?> { ["code"] = code };
        foreach (var (key, value) in extra ?? new Dictionary<string, object?>())
        {
            extensions[key] = value;
        }

        return TypedResults.Problem(detail, statusCode: status, title: title, extensions: extensions);
    }

    public static IResult Validation(IReadOnlyDictionary<string, string[]> errors) =>
        TypedResults.ValidationProblem(
            errors.ToDictionary(e => e.Key, e => e.Value),
            title: "The request is invalid.",
            extensions: new Dictionary<string, object?> { ["code"] = "validation_failed" });

    public static IResult Validation(string field, string message) =>
        Validation(new Dictionary<string, string[]> { [field] = [message] });

    public static IResult NotFound() => Problem(StatusCodes.Status404NotFound, "not_found", "Not found.");

    public static IResult InvalidRange() =>
        Validation("to", "'to' must be on or after 'from' (dates as yyyy-MM-dd, Europe/Zurich).");

    public static IResult RangeTooLarge(int maxDays) =>
        Problem(StatusCodes.Status400BadRequest, "range_too_large", "The date range is too large.",
            $"Request at most {maxDays} days at a time.");

    /// <summary>
    /// Controller model-binding failures (malformed JSON, a missing body, an unparsable query value) as
    /// <c>400 validation_failed</c>, the same contract as the validation errors returned by the actions.
    /// </summary>
    public static IActionResult InvalidModelState(ActionContext context)
    {
        var factory = context.HttpContext.RequestServices.GetRequiredService<ProblemDetailsFactory>();
        var problem = factory.CreateValidationProblemDetails(
            context.HttpContext, context.ModelState, StatusCodes.Status400BadRequest, "The request is invalid.");
        problem.Extensions["code"] = "validation_failed";
        return new BadRequestObjectResult(problem) { ContentTypes = { "application/problem+json" } };
    }

    /// <summary>Writes a problem from middleware (outside endpoint results).</summary>
    public static async Task WriteAsync(HttpContext context, int status, string code, string title, string? detail = null)
    {
        context.Response.StatusCode = status;
        var service = context.RequestServices.GetRequiredService<IProblemDetailsService>();
        await service.WriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails = { Status = status, Title = title, Detail = detail, Extensions = { ["code"] = code } },
        });
    }
}
