using System.Diagnostics;
using AttendanceManagement.Application.Time;
using AttendanceManagement.Domain.Time;
using Microsoft.Extensions.Logging;
using Polly.CircuitBreaker;
using Polly.Timeout;

namespace AttendanceManagement.Infrastructure.Time;

/// <summary>
/// One external provider behind a typed HttpClient. Retries, timeouts and the circuit breaker are applied by the
/// client's resilience handler (<see cref="TimeSourceServiceCollectionExtensions"/>); this class maps outcomes to
/// <see cref="TimeSourceUnavailableException"/> / <see cref="TimeSourceInvalidResponseException"/>. There is no
/// fallback to any clock: when no valid time is obtained, an exception is thrown.
/// </summary>
internal abstract class ExternalTimeClient(HttpClient httpClient, ExternalTimeEndpointOptions endpoint, ILogger logger)
    : IZurichTimeSource
{
    public string ProviderName => endpoint.ProviderName;

    /// <summary>Path and query, relative to the provider's base URL.</summary>
    protected abstract string RequestUri { get; }

    /// <summary>Validates a provider payload and turns it into a <see cref="ZurichTimestamp"/>. Never adjusts a time.</summary>
    protected abstract bool TryParse(string body, out ZurichTimestamp timestamp, out string reason);

    public async Task<ZurichTimestamp> GetCurrentAsync(CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();

        try
        {
            using var response = await httpClient.GetAsync(RequestUri, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                throw Unavailable($"HTTP {(int)response.StatusCode}", stopwatch);
            }

            // A cache that ignored no-cache would serve an old, internally consistent time: never accept it.
            if (response.Headers.Age is { } age && age > TimeSpan.Zero)
            {
                throw Invalid($"cached response (Age {age.TotalSeconds:0} s)", stopwatch);
            }

            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!TryParse(body, out var timestamp, out var reason))
            {
                throw Invalid(reason, stopwatch);
            }

            return timestamp;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The caller (the HTTP request, or the overall deadline) cancelled: not a provider failure.
            throw;
        }
        catch (BrokenCircuitException ex)
        {
            throw Unavailable("circuit open", stopwatch, ex, endpoint.Resilience.CircuitBreaker.BreakDuration);
        }
        catch (TimeoutRejectedException ex)
        {
            throw Unavailable("timed out", stopwatch, ex);
        }
        catch (HttpRequestException ex)
        {
            throw Unavailable($"transport error ({ex.HttpRequestError})", stopwatch, ex);
        }
        catch (OperationCanceledException ex)
        {
            throw Unavailable("request cancelled by the HTTP stack", stopwatch, ex);
        }
    }

    private TimeSourceUnavailableException Unavailable(string reason, Stopwatch stopwatch, Exception? inner = null, TimeSpan? retryAfter = null)
    {
        TimeSourceLog.Unavailable(logger, ProviderName, stopwatch.ElapsedMilliseconds, reason);
        return new TimeSourceUnavailableException($"Time provider {ProviderName} is unavailable: {reason}.", retryAfter, inner);
    }

    private TimeSourceInvalidResponseException Invalid(string reason, Stopwatch stopwatch)
    {
        TimeSourceLog.InvalidResponse(logger, ProviderName, stopwatch.ElapsedMilliseconds, reason);
        return new TimeSourceInvalidResponseException($"Time provider {ProviderName} returned an invalid response: {reason}.");
    }
}
