using System.Diagnostics;
using System.Net;
using AttendanceManagement.Application.Time;
using Microsoft.Extensions.Logging;

namespace AttendanceManagement.UnitTests.Infrastructure.Time;

public class TimeApiIoClientTests
{
    // ---------- Successful responses ----------

    [Fact]
    public async Task Returns_the_provider_time_with_its_Zurich_offset_and_source()
    {
        var handler = new FakeHttpHandler((_, _) => FakeHttpHandler.Json(TimeSourceHarness.ZoneJson()));
        using var harness = new TimeSourceHarness(handler);

        var ts = await harness.TimeSource.GetCurrentAsync(CancellationToken.None);

        var expected = new DateTimeOffset(2026, 12, 4, 10, 7, 30, TimeSpan.FromHours(1)).AddTicks(6040821);
        Assert.Equal(expected, ts.Value);
        Assert.Equal(TimeSpan.FromHours(1), ts.Value.Offset);
        Assert.Equal("timeapi.io", ts.Source);
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task Accepts_summer_time()
    {
        var handler = new FakeHttpHandler((_, _) =>
            FakeHttpHandler.Json(TimeSourceHarness.ZoneJson("2026-07-15T08:00:00", 7200, dst: true)));
        using var harness = new TimeSourceHarness(handler);

        var ts = await harness.TimeSource.GetCurrentAsync(CancellationToken.None);

        Assert.Equal(new DateTimeOffset(2026, 7, 15, 8, 0, 0, TimeSpan.FromHours(2)), ts.Value);
    }

    [Theory]
    [InlineData(7200, true, "2026-10-25T00:30:00Z")]  // first 02:30 (CEST)
    [InlineData(3600, false, "2026-10-25T01:30:00Z")] // second 02:30 (CET)
    public async Task Resolves_the_repeated_hour_when_clocks_fall_back_by_the_reported_offset(
        long offsetSeconds, bool dst, string expectedUtc)
    {
        var handler = new FakeHttpHandler((_, _) =>
            FakeHttpHandler.Json(TimeSourceHarness.ZoneJson("2026-10-25T02:30:00", offsetSeconds, dst)));
        using var harness = new TimeSourceHarness(handler);

        var ts = await harness.TimeSource.GetCurrentAsync(CancellationToken.None);

        Assert.Equal(DateTimeOffset.Parse(expectedUtc, System.Globalization.CultureInfo.InvariantCulture), ts.Value);
    }

    [Fact]
    public async Task Accepts_local_time_without_fractional_seconds_and_without_dst_flag()
    {
        var handler = new FakeHttpHandler((_, _) =>
            FakeHttpHandler.Json(TimeSourceHarness.ZoneJson("2026-12-04T10:07:30", 3600, dst: null)));
        using var harness = new TimeSourceHarness(handler);

        var ts = await harness.TimeSource.GetCurrentAsync(CancellationToken.None);

        Assert.Equal(new DateTimeOffset(2026, 12, 4, 10, 7, 30, TimeSpan.FromHours(1)), ts.Value);
    }

    // ---------- Invalid payloads: 503 "invalid", never retried ----------

    public static TheoryData<string, string> InvalidPayloads => new()
    {
        { "wrong time zone", TimeSourceHarness.ZoneJson(timeZone: "Europe/Berlin") },
        { "UTC offset", TimeSourceHarness.ZoneJson(offsetSeconds: 0) },
        { "summer offset in December", TimeSourceHarness.ZoneJson(offsetSeconds: 7200, dst: true) },
        { "DST flag contradicts offset", TimeSourceHarness.ZoneJson(offsetSeconds: 3600, dst: true) },
        { "non-existent spring-forward time", TimeSourceHarness.ZoneJson("2027-03-28T02:30:00", 3600, dst: false) },
        { "missing offset", TimeSourceHarness.ZoneJson(offsetSeconds: null) },
        { "local time carries a UTC designator", TimeSourceHarness.ZoneJson("2026-12-04T09:07:30Z") },
        { "unparseable local time", TimeSourceHarness.ZoneJson("yesterday") },
        { "missing local time", """{"timeZone":"Europe/Zurich","currentUtcOffset":{"seconds":3600}}""" },
        { "malformed JSON", """{"timeZone":"Europe/Zur""" },
        { "JSON null", "null" },
    };

    [Theory]
    [MemberData(nameof(InvalidPayloads))]
    public async Task Rejects_invalid_payloads_without_retrying(string _, string body)
    {
        var handler = new FakeHttpHandler((_, _) => FakeHttpHandler.Json(body));
        using var harness = new TimeSourceHarness(handler);

        await Assert.ThrowsAsync<TimeSourceInvalidResponseException>(() =>
            harness.TimeSource.GetCurrentAsync(CancellationToken.None));
        Assert.Equal(1, handler.Calls);
    }

    // ---------- Transient failures: retried, then 503 "unavailable" ----------

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.RequestTimeout)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task Retries_a_transient_status_and_then_succeeds(HttpStatusCode transient)
    {
        var handler = new FakeHttpHandler((call, _) =>
            call == 1 ? FakeHttpHandler.Status(transient) : FakeHttpHandler.Json(TimeSourceHarness.ZoneJson()));
        using var harness = new TimeSourceHarness(handler);

        var ts = await harness.TimeSource.GetCurrentAsync(CancellationToken.None);

        Assert.Equal(TimeSpan.FromHours(1), ts.Value.Offset);
        Assert.Equal(2, handler.Calls);
    }

    [Fact]
    public async Task Retries_a_transport_error_and_then_succeeds()
    {
        var handler = new FakeHttpHandler((call, _) =>
            call == 1 ? throw new HttpRequestException("connection reset") : FakeHttpHandler.Json(TimeSourceHarness.ZoneJson()));
        using var harness = new TimeSourceHarness(handler);

        await harness.TimeSource.GetCurrentAsync(CancellationToken.None);

        Assert.Equal(2, handler.Calls);
    }

    [Fact]
    public async Task Gives_up_after_the_configured_retries_with_unavailable()
    {
        var handler = new FakeHttpHandler((_, _) => FakeHttpHandler.Status(HttpStatusCode.BadGateway));
        using var harness = new TimeSourceHarness(handler);

        await Assert.ThrowsAsync<TimeSourceUnavailableException>(() =>
            harness.TimeSource.GetCurrentAsync(CancellationToken.None));
        Assert.Equal(3, handler.Calls); // 1 attempt + 2 retries
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Unauthorized)]
    public async Task Does_not_retry_a_non_transient_status(HttpStatusCode status)
    {
        var handler = new FakeHttpHandler((_, _) => FakeHttpHandler.Status(status));
        using var harness = new TimeSourceHarness(handler);

        await Assert.ThrowsAsync<TimeSourceUnavailableException>(() =>
            harness.TimeSource.GetCurrentAsync(CancellationToken.None));
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task A_hanging_attempt_times_out_and_the_retry_succeeds()
    {
        var handler = new FakeHttpHandler((call, ct) =>
            call == 1 ? FakeHttpHandler.Hang(ct) : FakeHttpHandler.Json(TimeSourceHarness.ZoneJson()));
        using var harness = new TimeSourceHarness(handler);

        await harness.TimeSource.GetCurrentAsync(CancellationToken.None);

        Assert.Equal(2, handler.Calls);
    }

    [Fact]
    public async Task The_total_timeout_bounds_the_whole_call()
    {
        var handler = new FakeHttpHandler((_, ct) => FakeHttpHandler.Hang(ct));
        using var harness = new TimeSourceHarness(handler, new Dictionary<string, string?>
        {
            ["TimeProvider:Primary:Resilience:AttemptTimeout"] = "00:00:00.300",
            ["TimeProvider:Primary:Resilience:MaxRetryAttempts"] = "5",
            ["TimeProvider:Primary:Resilience:TotalTimeout"] = "00:00:00.700",
        });
        var stopwatch = Stopwatch.StartNew();

        await Assert.ThrowsAsync<TimeSourceUnavailableException>(() =>
            harness.TimeSource.GetCurrentAsync(CancellationToken.None));

        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(2), $"took {stopwatch.Elapsed}");
        Assert.InRange(handler.Calls, 1, 3); // 6 attempts would have been allowed without the total timeout
    }

    // ---------- Circuit breaker ----------

    [Fact]
    public async Task Circuit_opens_after_repeated_failures_and_then_fails_fast_with_retry_after()
    {
        var handler = new FakeHttpHandler((_, _) => FakeHttpHandler.Status(HttpStatusCode.InternalServerError));
        using var harness = new TimeSourceHarness(handler, new Dictionary<string, string?>
        {
            ["TimeProvider:Primary:Resilience:CircuitBreaker:MinimumThroughput"] = "2",
            ["TimeProvider:Primary:Resilience:CircuitBreaker:BreakDuration"] = "00:00:05",
        });

        await Assert.ThrowsAsync<TimeSourceUnavailableException>(() =>
            harness.TimeSource.GetCurrentAsync(CancellationToken.None));
        var callsWhenOpened = handler.Calls;

        var stopwatch = Stopwatch.StartNew();
        var ex = await Assert.ThrowsAsync<TimeSourceUnavailableException>(() =>
            harness.TimeSource.GetCurrentAsync(CancellationToken.None));

        Assert.Equal(2, callsWhenOpened);           // opened after 2 failed attempts
        Assert.Equal(callsWhenOpened, handler.Calls); // the second call never reached the provider
        Assert.Equal(TimeSpan.FromSeconds(5), ex.RetryAfter);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromMilliseconds(500), $"took {stopwatch.Elapsed}");
        Assert.Contains(harness.Logs.Entries, e => e.EventId.Id == 1002); // circuit opened
    }

    // ---------- Cancellation and logging ----------

    [Fact]
    public async Task Caller_cancellation_is_not_reported_as_a_provider_failure()
    {
        var handler = new FakeHttpHandler((_, ct) => FakeHttpHandler.Hang(ct));
        using var harness = new TimeSourceHarness(handler);
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

        var ex = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => harness.TimeSource.GetCurrentAsync(cts.Token));

        Assert.IsNotAssignableFrom<TimeSourceException>(ex);
    }

    [Fact]
    public async Task Each_failed_attempt_and_the_final_failure_are_logged()
    {
        var handler = new FakeHttpHandler((_, _) => FakeHttpHandler.Status(HttpStatusCode.ServiceUnavailable));
        using var harness = new TimeSourceHarness(handler);

        await Assert.ThrowsAsync<TimeSourceUnavailableException>(() =>
            harness.TimeSource.GetCurrentAsync(CancellationToken.None));

        var entries = harness.Logs.Entries;
        var attempts = entries.Where(e => e.EventId.Id == 1001).ToList();
        Assert.Equal(2, attempts.Count);
        Assert.All(attempts, e => Assert.Contains("HTTP 503", e.Message, StringComparison.Ordinal));
        var providerFailure = Assert.Single(entries, e => e.EventId.Id == 1005);
        Assert.Contains("timeapi.io", providerFailure.Message, StringComparison.Ordinal);
        var final = Assert.Single(entries, e => e.EventId.Id == 1008);
        Assert.Equal(LogLevel.Error, final.Level);
        Assert.Contains("NOT recorded", final.Message, StringComparison.Ordinal);
    }
}
