using Microsoft.Extensions.Logging;

namespace AttendanceManagement.Infrastructure.Time;

/// <summary>
/// Diagnostics for the external time provider. These messages never contain employee data: the time client
/// doesn't know who is punching. The request's trace id comes from the logging scope.
/// </summary>
internal static partial class TimeSourceLog
{
    public const string CategoryName = "AttendanceManagement.Infrastructure.Time.ExternalTimeSource";

    [LoggerMessage(EventId = 1001, Level = LogLevel.Warning,
        Message = "Time provider {Provider} attempt {AttemptNumber} failed ({Outcome}); retrying in {RetryDelayMs} ms")]
    public static partial void AttemptFailed(ILogger logger, string provider, int attemptNumber, string outcome, double retryDelayMs);

    [LoggerMessage(EventId = 1002, Level = LogLevel.Error,
        Message = "Time provider {Provider} circuit OPENED for {BreakDurationMs} ms after {Outcome}; punches fail fast until it closes")]
    public static partial void CircuitOpened(ILogger logger, string provider, double breakDurationMs, string outcome);

    [LoggerMessage(EventId = 1003, Level = LogLevel.Information,
        Message = "Time provider {Provider} circuit HALF-OPEN; trying one request")]
    public static partial void CircuitHalfOpened(ILogger logger, string provider);

    [LoggerMessage(EventId = 1004, Level = LogLevel.Information,
        Message = "Time provider {Provider} circuit CLOSED; provider is healthy again")]
    public static partial void CircuitClosed(ILogger logger, string provider);

    [LoggerMessage(EventId = 1005, Level = LogLevel.Error,
        Message = "Time provider {Provider} unavailable after {ElapsedMs} ms: {Reason}")]
    public static partial void Unavailable(ILogger logger, string provider, long elapsedMs, string reason);

    [LoggerMessage(EventId = 1006, Level = LogLevel.Error,
        Message = "Time provider {Provider} returned an invalid response after {ElapsedMs} ms: {Reason}")]
    public static partial void InvalidResponse(ILogger logger, string provider, long elapsedMs, string reason);

    [LoggerMessage(EventId = 1007, Level = LogLevel.Warning,
        Message = "Time provider {Provider} gave no valid time after {ElapsedMs} ms ({Kind}); asking secondary provider {Secondary}")]
    public static partial void FailingOver(ILogger logger, string provider, long elapsedMs, string kind, string secondary);

    [LoggerMessage(EventId = 1008, Level = LogLevel.Error,
        Message = "No valid time from {Providers} after {ElapsedMs} ms. The punch was NOT recorded")]
    public static partial void NoValidTime(ILogger logger, string providers, long elapsedMs);
}
