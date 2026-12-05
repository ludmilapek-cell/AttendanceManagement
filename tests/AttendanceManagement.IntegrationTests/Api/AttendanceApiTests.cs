using System.Net;
using AttendanceManagement.Application.Time;
using Microsoft.AspNetCore.Hosting;

namespace AttendanceManagement.IntegrationTests.Api;

[Collection(ApiCollection.Name)]
public class AttendanceApiTests : IDisposable
{
    private readonly ApiTestHost _host;

    public AttendanceApiTests(ApiTestHost host)
    {
        _host = host;
        _host.Time.Reset();
    }

    public void Dispose() => _host.Time.Reset();

    [Fact]
    public async Task Clock_in_then_clock_out_records_provider_times_with_the_Zurich_offset()
    {
        var (client, _, _) = await _host.NewEmployeeAsync();
        _host.Time.NextValue = new DateTimeOffset(2026, 12, 4, 8, 0, 0, TimeSpan.FromHours(1));

        using var clockIn = await client.PostAsync("/api/attendance/clock-in", null);

        Assert.Equal(HttpStatusCode.Created, clockIn.StatusCode);
        var shift = await clockIn.JsonAsync();
        Assert.Equal("2026-12-04T08:00:00+01:00", shift.GetProperty("clockInAt").GetString());
        Assert.Equal("fake-time-api", shift.GetProperty("clockInSource").GetString());
        Assert.True(shift.GetProperty("isOpen").GetBoolean());
        using (var location = await client.GetAsync(clockIn.Headers.Location))
        {
            Assert.Equal(HttpStatusCode.OK, location.StatusCode);
        }

        _host.Time.NextValue = new DateTimeOffset(2026, 12, 4, 16, 30, 0, TimeSpan.FromHours(1));
        using var clockOut = await client.PostAsync("/api/attendance/clock-out", null);

        Assert.Equal(HttpStatusCode.OK, clockOut.StatusCode);
        var closed = await clockOut.JsonAsync();
        Assert.Equal("2026-12-04T16:30:00+01:00", closed.GetProperty("clockOutAt").GetString());
        Assert.Equal(8.5 * 3600, closed.GetProperty("durationSeconds").GetInt64());
        Assert.False(closed.GetProperty("isOpen").GetBoolean());
        client.Dispose();
    }

    [Fact]
    public async Task Clocking_in_twice_returns_409_with_the_open_shift_and_no_second_time_lookup()
    {
        var (client, _, _) = await _host.NewEmployeeAsync();
        using var first = await client.PostAsync("/api/attendance/clock-in", null);
        var firstShift = await first.JsonAsync();
        var calls = _host.Time.Calls;

        using var second = await client.PostAsync("/api/attendance/clock-in", null);

        var problem = await second.AssertProblemAsync(HttpStatusCode.Conflict, "already_clocked_in");
        Assert.Equal(firstShift.GetProperty("id").GetGuid(), problem.GetProperty("openShift").GetProperty("id").GetGuid());
        Assert.Equal(calls, _host.Time.Calls);
        client.Dispose();
    }

    [Fact]
    public async Task Clocking_out_when_not_clocked_in_returns_409_with_the_last_shift()
    {
        var (client, _, _) = await _host.NewEmployeeAsync();

        using var none = await client.PostAsync("/api/attendance/clock-out", null);
        var noneBody = await none.AssertProblemAsync(HttpStatusCode.Conflict, "not_clocked_in");
        Assert.Equal(System.Text.Json.JsonValueKind.Null, noneBody.GetProperty("lastShift").ValueKind);

        (await client.PostAsync("/api/attendance/clock-in", null)).Dispose();
        (await client.PostAsync("/api/attendance/clock-out", null)).Dispose();
        using var again = await client.PostAsync("/api/attendance/clock-out", null);

        var body = await again.AssertProblemAsync(HttpStatusCode.Conflict, "not_clocked_in");
        Assert.False(body.GetProperty("lastShift").GetProperty("isOpen").GetBoolean());
        client.Dispose();
    }

    [Fact]
    public async Task Time_provider_unavailable_returns_503_with_retry_after_and_records_nothing()
    {
        var (client, _, _) = await _host.NewEmployeeAsync();
        _host.Time.Failure = new TimeSourceUnavailableException("down", TimeSpan.FromSeconds(15));

        using var response = await client.PostAsync("/api/attendance/clock-in", null);

        var problem = await response.AssertProblemAsync(HttpStatusCode.ServiceUnavailable, "time_source_unavailable");
        Assert.Contains("NOT recorded", problem.GetProperty("detail").GetString(), StringComparison.Ordinal);
        Assert.Equal("15", response.Headers.RetryAfter?.Delta?.TotalSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture));
        _host.Time.Failure = null;
        using var status = await client.GetAsync("/api/attendance/status");
        Assert.Equal("clockedOut", (await status.JsonAsync()).GetProperty("state").GetString());
        client.Dispose();
    }

    [Fact]
    public async Task Invalid_provider_response_returns_503_and_records_nothing()
    {
        var (client, _, _) = await _host.NewEmployeeAsync();
        (await client.PostAsync("/api/attendance/clock-in", null)).Dispose();
        _host.Time.Failure = new TimeSourceInvalidResponseException("bad payload");

        using var response = await client.PostAsync("/api/attendance/clock-out", null);

        var problem = await response.AssertProblemAsync(HttpStatusCode.ServiceUnavailable, "time_source_invalid");
        Assert.Contains("clock-out was NOT recorded", problem.GetProperty("detail").GetString(), StringComparison.Ordinal);
        _host.Time.Failure = null;
        using var status = await client.GetAsync("/api/attendance/status");
        Assert.Equal("clockedIn", (await status.JsonAsync()).GetProperty("state").GetString());
        client.Dispose();
    }

    [Fact]
    public async Task Provider_time_earlier_than_the_clock_in_returns_503_and_keeps_the_shift_open()
    {
        var (client, _, _) = await _host.NewEmployeeAsync();
        _host.Time.NextValue = new DateTimeOffset(2026, 12, 4, 9, 0, 0, TimeSpan.FromHours(1));
        (await client.PostAsync("/api/attendance/clock-in", null)).Dispose();
        _host.Time.NextValue = new DateTimeOffset(2026, 12, 4, 8, 59, 0, TimeSpan.FromHours(1));

        using var response = await client.PostAsync("/api/attendance/clock-out", null);

        await response.AssertProblemAsync(HttpStatusCode.ServiceUnavailable, "time_source_inconsistent");
        using var status = await client.GetAsync("/api/attendance/status");
        Assert.Equal("clockedIn", (await status.JsonAsync()).GetProperty("state").GetString());
        client.Dispose();
    }

    [Fact]
    public async Task Clock_in_earlier_than_the_previous_clock_out_returns_503_and_creates_no_overlapping_shift()
    {
        var (client, _, _) = await _host.NewEmployeeAsync();
        _host.Time.NextValue = new DateTimeOffset(2026, 12, 4, 9, 0, 0, TimeSpan.FromHours(1));
        (await client.PostAsync("/api/attendance/clock-in", null)).Dispose();
        _host.Time.NextValue = new DateTimeOffset(2026, 12, 4, 12, 30, 0, TimeSpan.FromHours(1));
        (await client.PostAsync("/api/attendance/clock-out", null)).Dispose();
        _host.Time.NextValue = new DateTimeOffset(2026, 12, 4, 12, 29, 59, TimeSpan.FromHours(1)); // e.g. provider skew

        using var response = await client.PostAsync("/api/attendance/clock-in", null);

        var problem = await response.AssertProblemAsync(HttpStatusCode.ServiceUnavailable, "time_source_inconsistent");
        Assert.Contains("NOT recorded", problem.GetProperty("detail").GetString(), StringComparison.Ordinal);
        using var shifts = await client.GetAsync("/api/attendance/shifts?from=2026-12-04&to=2026-12-04");
        Assert.Equal(1, (await shifts.JsonAsync()).GetProperty("items").GetArrayLength());
        using var status = await client.GetAsync("/api/attendance/status");
        Assert.Equal("clockedOut", (await status.JsonAsync()).GetProperty("state").GetString());
        client.Dispose();
    }

    [Fact]
    public async Task Ten_parallel_clock_ins_create_exactly_one_shift()
    {
        var (client, _, _) = await _host.NewEmployeeAsync();

        var responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => client.PostAsync("/api/attendance/clock-in", null)));

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(9, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        foreach (var r in responses)
        {
            r.Dispose();
        }

        using var shifts = await client.GetAsync("/api/attendance/shifts?from=2026-12-04&to=2026-12-04");
        Assert.Single((await shifts.JsonAsync()).GetProperty("items").EnumerateArray());
        client.Dispose();
    }

    [Fact]
    public async Task Shift_list_validates_the_date_range()
    {
        var (client, _, _) = await _host.NewEmployeeAsync();

        using var missing = await client.GetAsync("/api/attendance/shifts");
        using var reversed = await client.GetAsync("/api/attendance/shifts?from=2026-12-05&to=2026-12-04");
        using var tooLarge = await client.GetAsync("/api/attendance/shifts?from=2026-01-01&to=2026-12-31");

        await missing.AssertProblemAsync(HttpStatusCode.BadRequest, "validation_failed");
        await reversed.AssertProblemAsync(HttpStatusCode.BadRequest, "validation_failed");
        await tooLarge.AssertProblemAsync(HttpStatusCode.BadRequest, "range_too_large");
        client.Dispose();
    }

    [Fact]
    public async Task An_open_shift_is_flagged_overdue_by_the_display_clock_only()
    {
        var (client, _, email) = await _host.NewEmployeeAsync();
        _host.Time.NextValue = FakeZurichTimeSource.Base;
        (await client.PostAsync("/api/attendance/clock-in", null)).Dispose();
        _host.DisplayClock.SetUtcNow(Max(_host.DisplayClock.GetUtcNow(), FakeZurichTimeSource.Base));
        using var fresh = await client.GetAsync("/api/attendance/status");

        // The same TimeProvider drives cookie expiry, so the 8 h session has ended: sign in again.
        // FakeTimeProvider only moves forward, which keeps the other tests unaffected.
        _host.DisplayClock.Advance(TimeSpan.FromHours(17));
        using var again = await _host.LoginAsync(email, "Initial-Password-1");
        using var later = await again.GetAsync("/api/attendance/status");

        Assert.False((await fresh.JsonAsync()).GetProperty("openShift").GetProperty("isOverdue").GetBoolean());
        Assert.True((await later.JsonAsync()).GetProperty("openShift").GetProperty("isOverdue").GetBoolean());
        client.Dispose();
    }

    private static DateTimeOffset Max(DateTimeOffset a, DateTimeOffset b) => a > b ? a : b;

    [Fact]
    public async Task Punches_are_rate_limited_per_user()
    {
        await using var limited = _host.Factory.WithWebHostBuilder(b => b.UseSetting("RateLimiting:Punch:PermitLimit", "2"));
        var (_, _, email) = await _host.NewEmployeeAsync();
        using var client = await _host.LoginAsync(email, "Initial-Password-1", limited);

        (await client.PostAsync("/api/attendance/clock-in", null)).Dispose();
        (await client.PostAsync("/api/attendance/clock-out", null)).Dispose();
        using var third = await client.PostAsync("/api/attendance/clock-in", null);

        await third.AssertProblemAsync(HttpStatusCode.TooManyRequests, "rate_limited");
        Assert.NotNull(third.Headers.RetryAfter);
    }
}
