using System.Diagnostics;
using System.Net;
using AttendanceManagement.Application.Time;
using Microsoft.Extensions.Logging;

namespace AttendanceManagement.UnitTests.Infrastructure.Time;

/// <summary>Primary first; the secondary only when the primary gave no valid time (plan 2026-12-05).</summary>
public class FailoverZurichTimeSourceTests
{
    private static FakeHttpHandler PrimaryOk() => new((_, _) => FakeHttpHandler.Json(TimeSourceHarness.ZoneJson()));
    private static FakeHttpHandler SecondaryOk() => new((_, _) => FakeHttpHandler.Json(TimeSourceHarness.NowJson()));
    private static FakeHttpHandler Failing() => new((_, _) => FakeHttpHandler.Status(HttpStatusCode.BadGateway));

    [Fact]
    public async Task A_valid_primary_time_is_used_and_the_secondary_is_never_asked()
    {
        var secondary = SecondaryOk();
        using var harness = new TimeSourceHarness(PrimaryOk(), secondaryHandler: secondary);

        var ts = await harness.TimeSource.GetCurrentAsync(CancellationToken.None);

        Assert.Equal("timeapi.io", ts.Source);
        Assert.Equal(0, secondary.Calls);
        Assert.DoesNotContain(harness.Logs.Entries, e => e.EventId.Id == 1007);
    }

    [Fact]
    public async Task An_unavailable_primary_fails_over_to_the_secondary_which_is_recorded_as_the_source()
    {
        var primary = Failing();
        var secondary = SecondaryOk();
        using var harness = new TimeSourceHarness(primary, secondaryHandler: secondary);

        var ts = await harness.TimeSource.GetCurrentAsync(CancellationToken.None);

        Assert.Equal("time.now", ts.Source);
        Assert.Equal(3, primary.Calls); // the primary used its own retries first
        Assert.Equal(1, secondary.Calls);
        var failover = Assert.Single(harness.Logs.Entries, e => e.EventId.Id == 1007);
        Assert.Equal(LogLevel.Warning, failover.Level);
        Assert.Contains("timeapi.io", failover.Message, StringComparison.Ordinal);
        Assert.Contains("time.now", failover.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_invalid_primary_response_also_fails_over()
    {
        var primary = new FakeHttpHandler((_, _) => FakeHttpHandler.Json(TimeSourceHarness.ZoneJson(timeZone: "Europe/Berlin")));
        using var harness = new TimeSourceHarness(primary, secondaryHandler: SecondaryOk());

        var ts = await harness.TimeSource.GetCurrentAsync(CancellationToken.None);

        Assert.Equal("time.now", ts.Source);
        Assert.Contains(harness.Logs.Entries, e => e.EventId.Id == 1007 && e.Message.Contains("invalid response", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Both_providers_are_asked_for_an_uncached_time()
    {
        var primary = Failing();
        var secondary = SecondaryOk();
        using var harness = new TimeSourceHarness(primary, secondaryHandler: secondary);

        await harness.TimeSource.GetCurrentAsync(CancellationToken.None);

        foreach (var request in new[] { primary.LastRequest!, secondary.LastRequest! })
        {
            Assert.True(request.Headers.CacheControl is { NoCache: true, NoStore: true });
            Assert.Contains(request.Headers.Pragma, p => p.Name == "no-cache");
        }
    }

    [Fact]
    public async Task A_cached_primary_response_is_invalid_and_fails_over_to_the_secondary()
    {
        var primary = new FakeHttpHandler(async (_, _) =>
        {
            var response = await FakeHttpHandler.Json(TimeSourceHarness.ZoneJson());
            response.Headers.Age = TimeSpan.FromSeconds(30);
            return response;
        });
        var secondary = SecondaryOk();
        using var harness = new TimeSourceHarness(primary, secondaryHandler: secondary);

        var ts = await harness.TimeSource.GetCurrentAsync(CancellationToken.None);

        Assert.Equal("time.now", ts.Source);
        Assert.Equal(1, primary.Calls); // an invalid payload is not retried
        Assert.Contains(harness.Logs.Entries, e => e.EventId.Id == 1006 && e.Message.Contains("cached response", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_cached_response_from_the_secondary_is_refused_too()
    {
        var secondary = new FakeHttpHandler(async (_, _) =>
        {
            var response = await FakeHttpHandler.Json(TimeSourceHarness.NowJson());
            response.Headers.Age = TimeSpan.FromSeconds(1);
            return response;
        });
        using var harness = new TimeSourceHarness(Failing(), secondaryHandler: secondary);

        await Assert.ThrowsAnyAsync<TimeSourceException>(() => harness.TimeSource.GetCurrentAsync(CancellationToken.None));
    }

    [Fact]
    public async Task A_response_with_age_zero_is_fresh_and_accepted()
    {
        var primary = new FakeHttpHandler(async (_, _) =>
        {
            var response = await FakeHttpHandler.Json(TimeSourceHarness.ZoneJson());
            response.Headers.Age = TimeSpan.Zero;
            return response;
        });
        using var harness = new TimeSourceHarness(primary, secondaryHandler: SecondaryOk());

        Assert.Equal("timeapi.io", (await harness.TimeSource.GetCurrentAsync(CancellationToken.None)).Source);
    }

    [Fact]
    public async Task While_the_primary_circuit_is_open_punches_go_straight_to_the_secondary()
    {
        var primary = Failing();
        var secondary = SecondaryOk();
        using var harness = new TimeSourceHarness(primary, new Dictionary<string, string?>
        {
            ["TimeProvider:Primary:Resilience:CircuitBreaker:MinimumThroughput"] = "2",
        }, secondary);

        await harness.TimeSource.GetCurrentAsync(CancellationToken.None); // opens the primary circuit, then fails over
        var primaryCalls = primary.Calls;
        var stopwatch = Stopwatch.StartNew();

        var ts = await harness.TimeSource.GetCurrentAsync(CancellationToken.None);

        Assert.Equal("time.now", ts.Source);
        Assert.Equal(primaryCalls, primary.Calls); // the open circuit did not reach the primary
        Assert.True(stopwatch.Elapsed < TimeSpan.FromMilliseconds(500), $"took {stopwatch.Elapsed}");
    }

    [Fact]
    public async Task When_both_fail_nothing_is_returned_and_the_final_failure_is_logged()
    {
        using var harness = new TimeSourceHarness(Failing(), secondaryHandler: Failing());

        var ex = await Assert.ThrowsAsync<TimeSourceUnavailableException>(() => harness.TimeSource.GetCurrentAsync(CancellationToken.None));

        Assert.Null(ex.RetryAfter); // neither circuit is open: the API suggests its default
        var final = Assert.Single(harness.Logs.Entries, e => e.EventId.Id == 1008);
        Assert.Equal(LogLevel.Error, final.Level);
        Assert.Contains("timeapi.io, time.now", final.Message, StringComparison.Ordinal);
        Assert.Contains("NOT recorded", final.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task When_both_circuits_are_open_retry_after_is_the_shorter_break()
    {
        using var harness = new TimeSourceHarness(Failing(), new Dictionary<string, string?>
        {
            ["TimeProvider:Primary:Resilience:CircuitBreaker:MinimumThroughput"] = "2",
            ["TimeProvider:Secondary:Resilience:CircuitBreaker:MinimumThroughput"] = "2",
        }, Failing());
        await Assert.ThrowsAsync<TimeSourceUnavailableException>(() => harness.TimeSource.GetCurrentAsync(CancellationToken.None));

        var ex = await Assert.ThrowsAsync<TimeSourceUnavailableException>(() => harness.TimeSource.GetCurrentAsync(CancellationToken.None));

        Assert.Equal(TimeSpan.FromSeconds(5), ex.RetryAfter); // primary 5 s, secondary 7 s
    }

    [Fact]
    public async Task When_both_answer_with_invalid_data_the_failure_is_invalid()
    {
        var primary = new FakeHttpHandler((_, _) => FakeHttpHandler.Json("""{"timeZone":"Europe/Zur"""));
        var secondary = new FakeHttpHandler((_, _) => FakeHttpHandler.Json(TimeSourceHarness.NowJson(timeZone: "UTC")));
        using var harness = new TimeSourceHarness(primary, secondaryHandler: secondary);

        await Assert.ThrowsAsync<TimeSourceInvalidResponseException>(() => harness.TimeSource.GetCurrentAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Caller_cancellation_stops_without_asking_the_secondary()
    {
        var secondary = SecondaryOk();
        using var harness = new TimeSourceHarness(new FakeHttpHandler((_, ct) => FakeHttpHandler.Hang(ct)), secondaryHandler: secondary);
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

        var ex = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => harness.TimeSource.GetCurrentAsync(cts.Token));

        Assert.IsNotAssignableFrom<TimeSourceException>(ex);
        Assert.Equal(0, secondary.Calls);
    }

    [Fact]
    public async Task The_whole_lookup_stays_within_the_overall_total_when_both_hang()
    {
        var hang = new FakeHttpHandler((_, ct) => FakeHttpHandler.Hang(ct));
        using var harness = new TimeSourceHarness(hang, new Dictionary<string, string?>
        {
            ["TimeProvider:TotalTimeout"] = "00:00:01.200",
            ["TimeProvider:Primary:Resilience:TotalTimeout"] = "00:00:00.600",
            ["TimeProvider:Secondary:Resilience:TotalTimeout"] = "00:00:00.600",
        }, new FakeHttpHandler((_, ct) => FakeHttpHandler.Hang(ct)));
        var stopwatch = Stopwatch.StartNew();

        await Assert.ThrowsAsync<TimeSourceUnavailableException>(() => harness.TimeSource.GetCurrentAsync(CancellationToken.None));

        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(2), $"took {stopwatch.Elapsed}");
    }

    [Fact]
    public async Task With_the_secondary_disabled_the_primary_failure_is_final()
    {
        using var harness = new TimeSourceHarness(Failing()); // no secondary handler: Secondary:Enabled = false

        await Assert.ThrowsAsync<TimeSourceUnavailableException>(() => harness.TimeSource.GetCurrentAsync(CancellationToken.None));

        Assert.DoesNotContain(harness.Logs.Entries, e => e.EventId.Id == 1007);
        Assert.Contains(harness.Logs.Entries, e => e.EventId.Id == 1008);
    }
}
