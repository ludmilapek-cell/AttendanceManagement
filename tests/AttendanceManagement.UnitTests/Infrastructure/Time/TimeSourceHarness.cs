using AttendanceManagement.Application.Time;
using AttendanceManagement.Infrastructure.Time;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AttendanceManagement.UnitTests.Infrastructure.Time;

/// <summary>
/// Wires the real <see cref="TimeSourceServiceCollectionExtensions.AddExternalZurichTimeSource"/> registration
/// (options, validation, resilience pipeline) with a fake primary handler and short, test-friendly timings.
/// </summary>
internal sealed class TimeSourceHarness : IDisposable
{
    private readonly ServiceProvider _provider;

    public TimeSourceHarness(FakeHttpHandler handler, IDictionary<string, string?>? overrides = null)
    {
        var settings = new Dictionary<string, string?>
        {
            ["TimeProvider:BaseUrl"] = "https://time.test/",
            ["TimeProvider:ProviderName"] = "timeapi.io",
            ["TimeProvider:Resilience:AttemptTimeout"] = "00:00:00.250",
            ["TimeProvider:Resilience:MaxRetryAttempts"] = "2",
            ["TimeProvider:Resilience:BaseDelay"] = "00:00:00.010",
            ["TimeProvider:Resilience:TotalTimeout"] = "00:00:03",
            ["TimeProvider:Resilience:CircuitBreaker:FailureRatio"] = "0.5",
            ["TimeProvider:Resilience:CircuitBreaker:MinimumThroughput"] = "100", // effectively off unless a test lowers it
            ["TimeProvider:Resilience:CircuitBreaker:SamplingDuration"] = "00:00:30",
            ["TimeProvider:Resilience:CircuitBreaker:BreakDuration"] = "00:00:05",
        };
        foreach (var (key, value) in overrides ?? new Dictionary<string, string?>())
        {
            settings[key] = value;
        }

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection();
        services.AddLogging(logging => logging.AddProvider(Logs).SetMinimumLevel(LogLevel.Trace));
        services.AddExternalZurichTimeSource(configuration).ConfigurePrimaryHttpMessageHandler(() => handler);
        _provider = services.BuildServiceProvider();
    }

    public ListLoggerProvider Logs { get; } = new();

    public IZurichTimeSource TimeSource => _provider.GetRequiredService<IZurichTimeSource>();

    public void Dispose() => _provider.Dispose();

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
}
