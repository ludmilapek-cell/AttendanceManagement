using AttendanceManagement.Api.Errors;

namespace AttendanceManagement.Api.Auth;

/// <summary>
/// CSRF defence in addition to SameSite=Strict cookies: every state-changing /api request must carry
/// <c>X-Requested-With: XMLHttpRequest</c>. A browser can't add that header cross-site without a CORS preflight,
/// and the API allows no cross-origin requests.
/// </summary>
internal sealed class CsrfHeaderMiddleware(RequestDelegate next)
{
    public const string HeaderName = "X-Requested-With";
    public const string HeaderValue = "XMLHttpRequest";

    public async Task InvokeAsync(HttpContext context)
    {
        var request = context.Request;
        var isStateChanging = !(HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method) || HttpMethods.IsOptions(request.Method));

        if (isStateChanging && request.Path.StartsWithSegments("/api") &&
            !string.Equals(request.Headers[HeaderName], HeaderValue, StringComparison.Ordinal))
        {
            await ApiProblems.WriteAsync(context, StatusCodes.Status400BadRequest, "csrf_header_missing",
                $"State-changing requests must send the header '{HeaderName}: {HeaderValue}'.");
            return;
        }

        await next(context);
    }
}
