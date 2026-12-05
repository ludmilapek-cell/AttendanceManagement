using System.Globalization;
using System.Net;
using AttendanceManagement.Application.Time;

namespace AttendanceManagement.UnitTests.Infrastructure.Time;

/// <summary>The secondary provider (time.now) on its own: parsing, validation and its resilience pipeline.</summary>
public class TimeNowClientTests
{
    private static readonly FakeHttpHandler UnusedPrimary =
        new((_, _) => throw new InvalidOperationException("The primary is not part of these tests."));

    private static TimeSourceHarness Harness(FakeHttpHandler secondary) => new(UnusedPrimary, secondaryHandler: secondary);

    [Fact]
    public async Task Returns_the_provider_time_with_its_Zurich_offset_and_source()
    {
        var handler = new FakeHttpHandler((_, _) => FakeHttpHandler.Json(TimeSourceHarness.NowJson()));
        using var harness = Harness(handler);

        var ts = await harness.Secondary.GetCurrentAsync(CancellationToken.None);

        Assert.Equal(DateTimeOffset.Parse("2026-12-05T17:44:43.661483+01:00", CultureInfo.InvariantCulture), ts.Value);
        Assert.Equal(TimeSpan.FromHours(1), ts.Value.Offset);
        Assert.Equal("time.now", ts.Source);
    }

    [Fact]
    public async Task Calls_the_documented_endpoint()
    {
        var handler = new FakeHttpHandler((_, _) => FakeHttpHandler.Json(TimeSourceHarness.NowJson()));
        using var harness = Harness(handler);

        await harness.Secondary.GetCurrentAsync(CancellationToken.None);

        Assert.Equal("https://secondary.test/developer/api/timezone/Europe/Zurich", handler.LastRequestUri?.ToString());
    }

    [Fact]
    public async Task Accepts_summer_time()
    {
        var handler = new FakeHttpHandler((_, _) => FakeHttpHandler.Json(TimeSourceHarness.NowJson("2026-07-15T08:00:00+02:00")));
        using var harness = Harness(handler);

        var ts = await harness.Secondary.GetCurrentAsync(CancellationToken.None);

        Assert.Equal(new DateTimeOffset(2026, 7, 15, 8, 0, 0, TimeSpan.FromHours(2)), ts.Value);
    }

    [Theory]
    [InlineData("2026-10-25T02:30:00+02:00", "2026-10-25T00:30:00Z")] // first 02:30 (CEST)
    [InlineData("2026-10-25T02:30:00+01:00", "2026-10-25T01:30:00Z")] // second 02:30 (CET)
    public async Task Resolves_the_repeated_hour_when_clocks_fall_back_by_the_reported_offset(string datetime, string expectedUtc)
    {
        var handler = new FakeHttpHandler((_, _) => FakeHttpHandler.Json(TimeSourceHarness.NowJson(datetime)));
        using var harness = Harness(handler);

        var ts = await harness.Secondary.GetCurrentAsync(CancellationToken.None);

        Assert.Equal(DateTimeOffset.Parse(expectedUtc, CultureInfo.InvariantCulture), ts.Value);
    }

    [Fact]
    public async Task Accepts_a_response_without_the_optional_cross_check_fields()
    {
        var handler = new FakeHttpHandler((_, _) => FakeHttpHandler.Json(TimeSourceHarness.NowJson(omitDerived: true)));
        using var harness = Harness(handler);

        var ts = await harness.Secondary.GetCurrentAsync(CancellationToken.None);

        Assert.Equal(TimeSpan.FromHours(1), ts.Value.Offset);
    }

    public static TheoryData<string, string> InvalidPayloads => new()
    {
        { "wrong time zone", TimeSourceHarness.NowJson(timeZone: "Europe/Berlin") },
        { "UTC designator instead of an offset", TimeSourceHarness.NowJson("2026-12-05T16:44:43Z", utcOffset: "+01:00") },
        { "no offset at all", TimeSourceHarness.NowJson("2026-12-05T17:44:43", utcOffset: "+01:00") },
        { "UTC offset", TimeSourceHarness.NowJson("2026-12-05T16:44:43+00:00") },
        { "summer offset in December", TimeSourceHarness.NowJson("2026-12-05T18:44:43+02:00") },
        { "non-existent spring-forward time", TimeSourceHarness.NowJson("2027-03-28T02:30:00+01:00") },
        { "utc_offset contradicts datetime", TimeSourceHarness.NowJson(utcOffset: "+02:00") },
        { "DST flag contradicts offset", TimeSourceHarness.NowJson(dst: true) },
        { "utc_datetime disagrees", TimeSourceHarness.NowJson(utcDatetime: "2026-12-05T16:40:00.000000Z") },
        { "unixtime disagrees", TimeSourceHarness.NowJson(unixtime: 1796489000) },
        { "missing datetime", """{"timezone":"Europe/Zurich","utc_offset":"+01:00"}""" },
        { "malformed JSON", """{"timezone":"Europe/Zur""" },
        { "JSON null", "null" },
    };

    [Theory]
    [MemberData(nameof(InvalidPayloads))]
    public async Task Rejects_invalid_payloads_without_retrying(string _, string body)
    {
        var handler = new FakeHttpHandler((_, _) => FakeHttpHandler.Json(body));
        using var harness = Harness(handler);

        await Assert.ThrowsAsync<TimeSourceInvalidResponseException>(() => harness.Secondary.GetCurrentAsync(CancellationToken.None));
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task Retries_a_transient_failure_once_and_then_succeeds()
    {
        var handler = new FakeHttpHandler((call, _) =>
            call == 1 ? FakeHttpHandler.Status(HttpStatusCode.BadGateway) : FakeHttpHandler.Json(TimeSourceHarness.NowJson()));
        using var harness = Harness(handler);

        await harness.Secondary.GetCurrentAsync(CancellationToken.None);

        Assert.Equal(2, handler.Calls);
    }

    [Fact]
    public async Task Gives_up_after_its_own_retry_budget()
    {
        var handler = new FakeHttpHandler((_, ct) => FakeHttpHandler.Hang(ct));
        using var harness = Harness(handler);

        await Assert.ThrowsAsync<TimeSourceUnavailableException>(() => harness.Secondary.GetCurrentAsync(CancellationToken.None));
        Assert.Equal(2, handler.Calls); // 1 attempt + 1 retry
    }
}
