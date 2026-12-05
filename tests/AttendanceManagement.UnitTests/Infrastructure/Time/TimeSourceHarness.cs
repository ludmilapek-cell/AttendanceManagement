using System.Globalization;
using AttendanceManagement.Application.Time;
using AttendanceManagement.Infrastructure.Time;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AttendanceManagement.UnitTests.Infrastructure.Time;

/// <summary>
/// Wires the real <see cref="TimeSourceServiceCollectionExtensions.AddExternalZurichTimeSource"/> registration
/// (options, validation, both resilience pipelines, failover) with fake HTTP handlers and short, test-friendly timings.
/// The secondary provider is enabled only when a handler for it is given.
/// </summary>
internal sealed class TimeSourceHarness : IDisposable
{
    private readonly ServiceProvider _provider;

    public TimeSourceHarness(
        FakeHttpHandler primaryHandler,
        IDictionary<string, string?>? overrides = null,
        FakeHttpHandler? secondaryHandler = null)
    {
        var settings = new Dictionary<string, string?>
        {
            ["TimeProvider:TotalTimeout"] = "00:00:06",
            ["TimeProvider:Primary:BaseUrl"] = "https://primary.test/",
            ["TimeProvider:Primary:ProviderName"] = "timeapi.io",
            ["TimeProvider:Primary:Resilience:AttemptTimeout"] = "00:00:00.250",
            ["TimeProvider:Primary:Resilience:MaxRetryAttempts"] = "2",
            ["TimeProvider:Primary:Resilience:BaseDelay"] = "00:00:00.010",
            ["TimeProvider:Primary:Resilience:TotalTimeout"] = "00:00:03",
            ["TimeProvider:Primary:Resilience:CircuitBreaker:FailureRatio"] = "0.5",
            ["TimeProvider:Primary:Resilience:CircuitBreaker:MinimumThroughput"] = "100", // effectively off unless a test lowers it
            ["TimeProvider:Primary:Resilience:CircuitBreaker:SamplingDuration"] = "00:00:30",
            ["TimeProvider:Primary:Resilience:CircuitBreaker:BreakDuration"] = "00:00:05",
            ["TimeProvider:Secondary:Enabled"] = secondaryHandler is null ? "false" : "true",
            ["TimeProvider:Secondary:BaseUrl"] = "https://secondary.test/",
            ["TimeProvider:Secondary:ProviderName"] = "time.now",
            ["TimeProvider:Secondary:Resilience:AttemptTimeout"] = "00:00:00.250",
            ["TimeProvider:Secondary:Resilience:MaxRetryAttempts"] = "1",
            ["TimeProvider:Secondary:Resilience:BaseDelay"] = "00:00:00.010",
            ["TimeProvider:Secondary:Resilience:TotalTimeout"] = "00:00:02",
            ["TimeProvider:Secondary:Resilience:CircuitBreaker:FailureRatio"] = "0.5",
            ["TimeProvider:Secondary:Resilience:CircuitBreaker:MinimumThroughput"] = "100",
            ["TimeProvider:Secondary:Resilience:CircuitBreaker:SamplingDuration"] = "00:00:30",
            ["TimeProvider:Secondary:Resilience:CircuitBreaker:BreakDuration"] = "00:00:07",
        };
        foreach (var (key, value) in overrides ?? new Dictionary<string, string?>())
        {
            settings[key] = value;
        }

        var unusedSecondary = new FakeHttpHandler((_, _) => throw new InvalidOperationException("The secondary must not be called."));
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection();
        services.AddLogging(logging => logging.AddProvider(Logs).SetMinimumLevel(LogLevel.Trace));
        services.AddExternalZurichTimeSource(configuration);
        services.AddHttpClient(TimeSourceServiceCollectionExtensions.PrimaryClientName)
            .ConfigurePrimaryHttpMessageHandler(() => primaryHandler);
        services.AddHttpClient(TimeSourceServiceCollectionExtensions.SecondaryClientName)
            .ConfigurePrimaryHttpMessageHandler(() => secondaryHandler ?? unusedSecondary);
        _provider = services.BuildServiceProvider();
    }

    public ListLoggerProvider Logs { get; } = new();

    /// <summary>What the punch use cases get: primary, then secondary on failure.</summary>
    public IZurichTimeSource TimeSource => _provider.GetRequiredService<IZurichTimeSource>();

    /// <summary>The time.now client on its own (with its resilience pipeline), for parsing and resilience tests.</summary>
    public IZurichTimeSource Secondary => _provider.GetRequiredService<TimeNowClient>();

    public void Dispose() => _provider.Dispose();

    /// <summary>A timeapi.io zone response.</summary>
    public static string ZoneJson(
        string localTime = "2026-12-04T10:07:30.6040821",
        long? offsetSeconds = 3600,
        bool? dst = false,
        string timeZone = "Europe/Zurich")
    {
        var offset = offsetSeconds is null ? "null" : $$"""{"seconds":{{offsetSeconds}},"milliseconds":{{offsetSeconds * 1000}}}""";
        var dstJson = dst is null ? "null" : dst.Value ? "true" : "false";
        return $$"""
            {"timeZone":"{{timeZone}}","currentLocalTime":"{{localTime}}","currentUtcOffset":{{offset}},
             "standardUtcOffset":{"seconds":3600},"hasDayLightSaving":true,"isDayLightSavingActive":{{dstJson}}}
            """;
    }

    /// <summary>
    /// A time.now timezone response. By default utc_offset, utc_datetime, unixtime and dst are derived from
    /// <paramref name="datetime"/>, so a test only overrides the field it wants to break.
    /// </summary>
    public static string NowJson(
        string datetime = "2026-12-05T17:44:43.661483+01:00",
        string? utcOffset = null,
        string? utcDatetime = null,
        long? unixtime = null,
        bool? dst = null,
        string timeZone = "Europe/Zurich",
        bool omitDerived = false)
    {
        var parsed = DateTimeOffset.TryParse(datetime, CultureInfo.InvariantCulture, DateTimeStyles.None, out var value);
        utcOffset ??= parsed ? (value.Offset < TimeSpan.Zero ? "-" : "+") + value.Offset.ToString(@"hh\:mm", CultureInfo.InvariantCulture) : "+01:00";
        utcDatetime ??= parsed ? value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.ffffff'Z'", CultureInfo.InvariantCulture) : null;
        unixtime ??= parsed ? value.ToUnixTimeSeconds() : null;
        dst ??= parsed && value.Offset == TimeSpan.FromHours(2);

        var derived = omitDerived
            ? string.Empty
            : $$""","utc_datetime":{{Quote(utcDatetime)}},"unixtime":{{unixtime?.ToString(CultureInfo.InvariantCulture) ?? "null"}},"dst":{{(dst.Value ? "true" : "false")}}""";
        return $$"""{"abbreviation":"CET","timezone":"{{timeZone}}","datetime":"{{datetime}}","utc_offset":"{{utcOffset}}"{{derived}},"week_number":49}""";
    }

    private static string Quote(string? value) => value is null ? "null" : $"\"{value}\"";
}
