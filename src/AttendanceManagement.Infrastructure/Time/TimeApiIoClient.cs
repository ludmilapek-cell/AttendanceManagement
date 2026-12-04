using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using AttendanceManagement.Application.Time;
using AttendanceManagement.Domain.Time;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Polly.CircuitBreaker;
using Polly.Timeout;

namespace AttendanceManagement.Infrastructure.Time;

/// <summary>
/// <see cref="IZurichTimeSource"/> backed by timeapi.io (<c>GET /api/timezone/zone?timeZone=Europe/Zurich</c>).
/// That endpoint returns the local time together with its UTC offset, so the instant is unambiguous even in the
/// repeated hour when clocks go back. Retries, timeouts and the circuit breaker are applied by the HttpClient's
/// resilience handler (<see cref="TimeSourceServiceCollectionExtensions"/>). There is no fallback of any kind.
/// </summary>
internal sealed class TimeApiIoClient(
    HttpClient httpClient,
    IOptions<ExternalTimeProviderOptions> options,
    ILoggerFactory loggerFactory) : IZurichTimeSource
{
    internal const string RequestUri = "api/timezone/zone?timeZone=Europe%2FZurich";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly string[] LocalTimeFormats = ["yyyy-MM-dd'T'HH:mm:ss.FFFFFFF", "yyyy-MM-dd'T'HH:mm:ss"];

    private readonly ExternalTimeProviderOptions _options = options.Value;
    private readonly ILogger _logger = loggerFactory.CreateLogger(TimeSourceLog.CategoryName);

    public async Task<ZurichTimestamp> GetCurrentAsync(CancellationToken cancellationToken)
    {
        var provider = _options.ProviderName;
        var stopwatch = Stopwatch.StartNew();

        try
        {
            using var response = await httpClient.GetAsync(RequestUri, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                throw Unavailable($"HTTP {(int)response.StatusCode}", stopwatch);
            }

            TimeApiIoZoneResponse? payload;
            try
            {
                payload = await response.Content.ReadFromJsonAsync<TimeApiIoZoneResponse>(JsonOptions, cancellationToken);
            }
            catch (JsonException ex)
            {
                throw Invalid("malformed JSON", stopwatch, ex);
            }

            if (!TryParse(payload, provider, out var timestamp, out var reason))
            {
                throw Invalid(reason, stopwatch);
            }

            return timestamp;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The caller (e.g. the HTTP request) was aborted: not a provider failure.
            throw;
        }
        catch (BrokenCircuitException ex)
        {
            throw Unavailable("circuit open", stopwatch, ex, _options.Resilience.CircuitBreaker.BreakDuration);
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

    /// <summary>Validates a provider payload and turns it into a <see cref="ZurichTimestamp"/>.</summary>
    internal static bool TryParse(TimeApiIoZoneResponse? payload, string provider, out ZurichTimestamp timestamp, out string reason)
    {
        timestamp = null!;

        if (payload is null)
        {
            reason = "empty response";
            return false;
        }

        if (!string.Equals(payload.TimeZone, ZurichTimeZone.Id, StringComparison.Ordinal))
        {
            reason = $"unexpected time zone '{payload.TimeZone}'";
            return false;
        }

        if (payload.CurrentLocalTime is null ||
            !DateTime.TryParseExact(payload.CurrentLocalTime, LocalTimeFormats, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var localTime))
        {
            reason = "missing or unparseable currentLocalTime";
            return false;
        }

        if (payload.CurrentUtcOffset?.Seconds is not { } offsetSeconds)
        {
            reason = "missing currentUtcOffset";
            return false;
        }

        var offset = TimeSpan.FromSeconds(offsetSeconds);
        if (offset != ZurichTimeZone.StandardOffset && offset != ZurichTimeZone.DaylightOffset)
        {
            reason = $"offset {offset} is not +01:00 or +02:00";
            return false;
        }

        if (payload.IsDayLightSavingActive is { } dst && dst != (offset == ZurichTimeZone.DaylightOffset))
        {
            reason = $"DST flag {dst} contradicts offset {offset}";
            return false;
        }

        try
        {
            timestamp = ZurichTimestamp.Create(new DateTimeOffset(localTime, offset), provider);
        }
        catch (ArgumentException ex)
        {
            reason = ex.Message;
            return false;
        }

        reason = string.Empty;
        return true;
    }

    private TimeSourceUnavailableException Unavailable(string reason, Stopwatch stopwatch, Exception? inner = null, TimeSpan? retryAfter = null)
    {
        TimeSourceLog.Unavailable(_logger, _options.ProviderName, stopwatch.ElapsedMilliseconds, reason);
        return new TimeSourceUnavailableException($"The time provider is unavailable: {reason}.", retryAfter, inner);
    }

    private TimeSourceInvalidResponseException Invalid(string reason, Stopwatch stopwatch, Exception? inner = null)
    {
        TimeSourceLog.InvalidResponse(_logger, _options.ProviderName, stopwatch.ElapsedMilliseconds, reason);
        return new TimeSourceInvalidResponseException($"The time provider returned an invalid response: {reason}.", inner);
    }
}

/// <summary>The fields of the timeapi.io zone response that are used.</summary>
internal sealed record TimeApiIoZoneResponse(
    string? TimeZone,
    string? CurrentLocalTime,
    TimeApiIoOffset? CurrentUtcOffset,
    bool? IsDayLightSavingActive);

internal sealed record TimeApiIoOffset(long? Seconds);
