using System.Diagnostics;
using AttendanceManagement.Application.Time;
using AttendanceManagement.Domain.Time;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AttendanceManagement.Infrastructure.Time;

/// <summary>
/// The <see cref="IZurichTimeSource"/> used by the punch use cases (plan 2026-12-05). It asks the primary provider
/// and, only if that gives <b>no valid time</b> (unavailable or invalid response), the secondary. A valid primary
/// time is never replaced, and both are never asked to pick one ("no time shopping"). Each provider has its own
/// circuit breaker; the whole lookup is bounded by <see cref="ExternalTimeProviderOptions.TotalTimeout"/>.
/// If neither gives a valid time, an exception is thrown (HTTP 503) and nothing is recorded. There is no clock fallback.
/// </summary>
internal sealed class FailoverZurichTimeSource(
    TimeApiIoClient primary,
    TimeNowClient secondary,
    IOptions<ExternalTimeProviderOptions> options,
    ILoggerFactory loggerFactory) : IZurichTimeSource
{
    private readonly ILogger _logger = loggerFactory.CreateLogger(TimeSourceLog.CategoryName);

    public async Task<ZurichTimestamp> GetCurrentAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var stopwatch = Stopwatch.StartNew();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(settings.TotalTimeout); // defence in depth: the providers' budgets already fit inside it

        TimeSourceException primaryFailure;
        try
        {
            return await AskAsync(primary, deadline.Token, cancellationToken);
        }
        catch (TimeSourceException) when (!settings.Secondary.Enabled)
        {
            TimeSourceLog.NoValidTime(_logger, primary.ProviderName, stopwatch.ElapsedMilliseconds);
            throw;
        }
        catch (TimeSourceException ex)
        {
            primaryFailure = ex;
        }

        TimeSourceLog.FailingOver(_logger, primary.ProviderName, stopwatch.ElapsedMilliseconds, Kind(primaryFailure), secondary.ProviderName);

        try
        {
            return await AskAsync(secondary, deadline.Token, cancellationToken);
        }
        catch (TimeSourceException secondaryFailure)
        {
            TimeSourceLog.NoValidTime(_logger, $"{primary.ProviderName}, {secondary.ProviderName}", stopwatch.ElapsedMilliseconds);
            throw Combine(primaryFailure, secondaryFailure);
        }
    }

    private static async Task<ZurichTimestamp> AskAsync(ExternalTimeClient client, CancellationToken deadline, CancellationToken caller)
    {
        try
        {
            return await client.GetCurrentAsync(deadline);
        }
        catch (OperationCanceledException ex) when (!caller.IsCancellationRequested)
        {
            // Our overall deadline, not the caller: the provider simply gave no time in the budget.
            throw new TimeSourceUnavailableException($"Time provider {client.ProviderName} did not answer within the overall time budget.", null, ex);
        }
    }

    /// <summary>
    /// Both failed. "Invalid" only if both answered with invalid data; otherwise "unavailable". Retry-After is the
    /// shorter of the two when both are known (open circuits), else unknown (the API then suggests 5 s).
    /// </summary>
    private static TimeSourceException Combine(TimeSourceException primaryFailure, TimeSourceException secondaryFailure)
    {
        if (primaryFailure is TimeSourceInvalidResponseException && secondaryFailure is TimeSourceInvalidResponseException)
        {
            return new TimeSourceInvalidResponseException("No time provider returned a valid time.", secondaryFailure);
        }

        TimeSpan? retryAfter =
            primaryFailure is TimeSourceUnavailableException { RetryAfter: { } a } &&
            secondaryFailure is TimeSourceUnavailableException { RetryAfter: { } b }
                ? (a < b ? a : b)
                : null;
        return new TimeSourceUnavailableException("No time provider gave a valid time.", retryAfter, secondaryFailure);
    }

    private static string Kind(TimeSourceException ex) =>
        ex is TimeSourceInvalidResponseException ? "invalid response" : "unavailable";
}
