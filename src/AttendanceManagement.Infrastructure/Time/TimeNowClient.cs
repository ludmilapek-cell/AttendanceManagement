using System.Globalization;
using System.Text.Json;
using AttendanceManagement.Domain.Time;
using Microsoft.Extensions.Logging;

namespace AttendanceManagement.Infrastructure.Time;

/// <summary>
/// Secondary provider: time.now (<c>GET /developer/api/timezone/Europe/Zurich</c>), asked only when the primary gave
/// no valid time. The response states the same instant three ways (local time with offset, UTC time, Unix seconds);
/// all of them must agree, and the offset must match the Europe/Zurich rules for that instant.
/// </summary>
internal sealed class TimeNowClient(HttpClient httpClient, ExternalTimeEndpointOptions endpoint, ILoggerFactory loggerFactory)
    : ExternalTimeClient(httpClient, endpoint, loggerFactory.CreateLogger(TimeSourceLog.CategoryName))
{
    internal const string Path = "developer/api/timezone/Europe/Zurich";

    private static readonly TimeSpan MaxDisagreement = TimeSpan.FromSeconds(1);
    private static readonly JsonSerializerOptions JsonOptions =
        new(JsonSerializerDefaults.Web) { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
    private static readonly string[] DateTimeFormats = ["yyyy-MM-dd'T'HH:mm:ss.FFFFFFFzzz", "yyyy-MM-dd'T'HH:mm:sszzz"];

    protected override string RequestUri => Path;

    protected override bool TryParse(string body, out ZurichTimestamp timestamp, out string reason)
    {
        timestamp = null!;
        TimeNowResponse? payload;
        try
        {
            payload = JsonSerializer.Deserialize<TimeNowResponse>(body, JsonOptions);
        }
        catch (JsonException)
        {
            reason = "malformed JSON";
            return false;
        }

        return TryParse(payload, ProviderName, out timestamp, out reason);
    }

    internal static bool TryParse(TimeNowResponse? payload, string provider, out ZurichTimestamp timestamp, out string reason)
    {
        timestamp = null!;

        if (payload is null)
        {
            reason = "empty response";
            return false;
        }

        if (!string.Equals(payload.Timezone, ZurichTimeZone.Id, StringComparison.Ordinal))
        {
            reason = $"unexpected time zone '{payload.Timezone}'";
            return false;
        }

        // The local time must carry an explicit offset ("Z" or no offset is rejected): that is what makes it unambiguous.
        if (payload.Datetime is null ||
            !DateTimeOffset.TryParseExact(payload.Datetime, DateTimeFormats, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var value))
        {
            reason = "missing or unparseable datetime";
            return false;
        }

        var offset = value.Offset;
        if (offset != ZurichTimeZone.StandardOffset && offset != ZurichTimeZone.DaylightOffset)
        {
            reason = $"offset {offset} is not +01:00 or +02:00";
            return false;
        }

        if (!string.Equals(payload.UtcOffset, FormatOffset(offset), StringComparison.Ordinal))
        {
            reason = $"utc_offset '{payload.UtcOffset}' contradicts datetime offset {FormatOffset(offset)}";
            return false;
        }

        if (payload.Dst is { } dst && dst != (offset == ZurichTimeZone.DaylightOffset))
        {
            reason = $"DST flag {dst} contradicts offset {offset}";
            return false;
        }

        if (payload.UtcDatetime is not null)
        {
            if (!DateTimeOffset.TryParse(payload.UtcDatetime, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal, out var utc) || (utc - value).Duration() > MaxDisagreement)
            {
                reason = "utc_datetime disagrees with datetime";
                return false;
            }
        }

        if (payload.Unixtime is { } unix && Math.Abs(unix - value.ToUnixTimeSeconds()) > (long)MaxDisagreement.TotalSeconds)
        {
            reason = "unixtime disagrees with datetime";
            return false;
        }

        try
        {
            timestamp = ZurichTimestamp.Create(value, provider);
        }
        catch (ArgumentException ex)
        {
            reason = ex.Message;
            return false;
        }

        reason = string.Empty;
        return true;
    }

    private static string FormatOffset(TimeSpan offset) =>
        (offset < TimeSpan.Zero ? "-" : "+") + offset.Duration().ToString(@"hh\:mm", CultureInfo.InvariantCulture);
}

/// <summary>The fields of the time.now timezone response that are used (snake_case JSON).</summary>
internal sealed record TimeNowResponse(
    string? Timezone,
    string? Datetime,
    string? UtcDatetime,
    long? Unixtime,
    string? UtcOffset,
    bool? Dst);
