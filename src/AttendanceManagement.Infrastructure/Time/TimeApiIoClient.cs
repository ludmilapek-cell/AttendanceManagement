using System.Globalization;
using System.Text.Json;
using AttendanceManagement.Domain.Time;
using Microsoft.Extensions.Logging;

namespace AttendanceManagement.Infrastructure.Time;

/// <summary>
/// Primary provider: timeapi.io (<c>GET /api/timezone/zone?timeZone=Europe/Zurich</c>). That endpoint returns the
/// local time together with its UTC offset, so the instant is unambiguous even in the repeated hour when clocks go back.
/// </summary>
internal sealed class TimeApiIoClient(HttpClient httpClient, ExternalTimeEndpointOptions endpoint, ILoggerFactory loggerFactory)
    : ExternalTimeClient(httpClient, endpoint, loggerFactory.CreateLogger(TimeSourceLog.CategoryName))
{
    internal const string Path = "api/timezone/zone?timeZone=Europe%2FZurich";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly string[] LocalTimeFormats = ["yyyy-MM-dd'T'HH:mm:ss.FFFFFFF", "yyyy-MM-dd'T'HH:mm:ss"];

    protected override string RequestUri => Path;

    protected override bool TryParse(string body, out ZurichTimestamp timestamp, out string reason)
    {
        TimeApiIoZoneResponse? payload;
        try
        {
            payload = JsonSerializer.Deserialize<TimeApiIoZoneResponse>(body, JsonOptions);
        }
        catch (JsonException)
        {
            timestamp = null!;
            reason = "malformed JSON";
            return false;
        }

        return TryParse(payload, ProviderName, out timestamp, out reason);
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
}

/// <summary>The fields of the timeapi.io zone response that are used.</summary>
internal sealed record TimeApiIoZoneResponse(
    string? TimeZone,
    string? CurrentLocalTime,
    TimeApiIoOffset? CurrentUtcOffset,
    bool? IsDayLightSavingActive);

internal sealed record TimeApiIoOffset(long? Seconds);
