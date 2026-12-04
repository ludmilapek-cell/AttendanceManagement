using AttendanceManagement.Application.Time;
using Microsoft.AspNetCore.Diagnostics;

namespace AttendanceManagement.Api.Errors;

/// <summary>
/// Maps a failed external time lookup to HTTP 503 (approved policy): the punch was NOT recorded and nothing was
/// written. Adds Retry-After (the circuit's break duration when it is open, otherwise a short default).
/// </summary>
internal sealed class TimeSourceExceptionHandler(IProblemDetailsService problemDetails) : IExceptionHandler
{
    private static readonly TimeSpan DefaultRetryAfter = TimeSpan.FromSeconds(5);

    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is not TimeSourceException timeSourceException)
        {
            return false;
        }

        var (code, retryAfter) = timeSourceException switch
        {
            TimeSourceUnavailableException unavailable => ("time_source_unavailable", unavailable.RetryAfter ?? DefaultRetryAfter),
            _ => ("time_source_invalid", DefaultRetryAfter),
        };

        await WriteAsync(httpContext, problemDetails, code, retryAfter);
        return true;
    }

    public static Task WriteAsync(HttpContext httpContext, IProblemDetailsService problemDetails, string code, TimeSpan retryAfter)
    {
        var action = httpContext.Request.Path.Value?.EndsWith("clock-out", StringComparison.OrdinalIgnoreCase) == true
            ? "clock-out"
            : "clock-in";

        httpContext.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        httpContext.Response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture);

        return problemDetails.WriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails =
            {
                Status = StatusCodes.Status503ServiceUnavailable,
                Title = "The official time service is temporarily unavailable.",
                Detail = $"Your {action} was NOT recorded. Please try again in a moment.",
                Extensions = { ["code"] = code },
            },
        }).AsTask();
    }
}

/// <summary>A 503 "time source" problem (with Retry-After) returned from an endpoint.</summary>
internal sealed class TimeSourceProblemResult(string code, TimeSpan retryAfter) : IResult
{
    public Task ExecuteAsync(HttpContext httpContext) =>
        TimeSourceExceptionHandler.WriteAsync(
            httpContext, httpContext.RequestServices.GetRequiredService<IProblemDetailsService>(), code, retryAfter);
}
