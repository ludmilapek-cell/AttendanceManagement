using AttendanceManagement.Domain.Attendance;

namespace AttendanceManagement.UnitTests.Domain;

public class ShiftTests
{
    private static readonly Guid TenantId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid EmployeeId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    [Fact]
    public void Open_records_clock_in_time_and_source_and_is_open()
    {
        var clockIn = Zurich.Timestamp(2026, 12, 4, 8, 0, 1, "timeapi.io");

        var shift = Shift.Open(TenantId, EmployeeId, clockIn);

        Assert.Equal(TenantId, shift.TenantId);
        Assert.Equal(EmployeeId, shift.EmployeeId);
        Assert.Equal(clockIn.Value, shift.ClockInAt);
        Assert.Equal("timeapi.io", shift.ClockInSource);
        Assert.True(shift.IsOpen);
        Assert.Null(shift.ClockOutAt);
        Assert.Null(shift.Duration);
    }

    [Fact]
    public void Open_requires_tenant_and_employee()
    {
        var clockIn = Zurich.Timestamp(2026, 12, 4, 8, 0, 1);

        Assert.Throws<ArgumentException>(() => Shift.Open(Guid.Empty, EmployeeId, clockIn));
        Assert.Throws<ArgumentException>(() => Shift.Open(TenantId, Guid.Empty, clockIn));
    }

    [Fact]
    public void Close_records_clock_out_and_duration()
    {
        var shift = Shift.Open(TenantId, EmployeeId, Zurich.Timestamp(2026, 12, 4, 8, 0, 1));

        var result = shift.Close(Zurich.Timestamp(2026, 12, 4, 16, 30, 1, "timeapi.io"));

        Assert.Equal(CloseShiftResult.Closed, result);
        Assert.False(shift.IsOpen);
        Assert.Equal(Zurich.At(2026, 12, 4, 16, 30, 1), shift.ClockOutAt);
        Assert.Equal("timeapi.io", shift.ClockOutSource);
        Assert.Equal(TimeSpan.FromHours(8.5), shift.Duration);
    }

    [Fact]
    public void Close_at_the_same_instant_is_allowed_with_zero_duration()
    {
        var shift = Shift.Open(TenantId, EmployeeId, Zurich.Timestamp(2026, 12, 4, 8, 0, 1));

        Assert.Equal(CloseShiftResult.Closed, shift.Close(Zurich.Timestamp(2026, 12, 4, 8, 0, 1)));
        Assert.Equal(TimeSpan.Zero, shift.Duration);
    }

    [Fact]
    public void Close_before_clock_in_is_rejected_and_never_clamped()
    {
        var shift = Shift.Open(TenantId, EmployeeId, Zurich.Timestamp(2026, 12, 4, 8, 0, 1));

        var result = shift.Close(Zurich.Timestamp(2026, 12, 4, 7, 59, 1));

        Assert.Equal(CloseShiftResult.ClockOutBeforeClockIn, result);
        Assert.True(shift.IsOpen);
        Assert.Null(shift.ClockOutAt);
        Assert.Null(shift.ClockOutSource);
    }

    [Fact]
    public void Close_of_a_closed_shift_is_rejected_and_keeps_the_original_clock_out()
    {
        var shift = Shift.Open(TenantId, EmployeeId, Zurich.Timestamp(2026, 12, 4, 8, 0, 1));
        shift.Close(Zurich.Timestamp(2026, 12, 4, 16, 0, 1));

        var result = shift.Close(Zurich.Timestamp(2026, 12, 4, 17, 0, 1));

        Assert.Equal(CloseShiftResult.AlreadyClosed, result);
        Assert.Equal(Zurich.At(2026, 12, 4, 16, 0, 1), shift.ClockOutAt);
    }

    [Fact]
    public void Duration_on_the_night_clocks_fall_back_is_nine_hours()
    {
        // 2026-10-24 22:00 CEST → 2026-10-25 06:00 CET: 8 wall-clock hours, 9 real hours.
        var shift = Shift.Open(TenantId, EmployeeId, Zurich.Timestamp(2026, 10, 24, 22, 0, 2));
        shift.Close(Zurich.Timestamp(2026, 10, 25, 6, 0, 1));

        Assert.Equal(TimeSpan.FromHours(9), shift.Duration);
    }

    [Fact]
    public void Duration_on_the_night_clocks_spring_forward_is_seven_hours()
    {
        // 2027-03-27 22:00 CET → 2027-03-28 06:00 CEST: 8 wall-clock hours, 7 real hours.
        var shift = Shift.Open(TenantId, EmployeeId, Zurich.Timestamp(2027, 3, 27, 22, 0, 1));
        shift.Close(Zurich.Timestamp(2027, 3, 28, 6, 0, 2));

        Assert.Equal(TimeSpan.FromHours(7), shift.Duration);
    }

    [Fact]
    public void Duration_across_midnight_without_DST_change_is_eight_hours()
    {
        var shift = Shift.Open(TenantId, EmployeeId, Zurich.Timestamp(2026, 12, 4, 22, 0, 1));
        shift.Close(Zurich.Timestamp(2026, 12, 5, 6, 0, 1));

        Assert.Equal(TimeSpan.FromHours(8), shift.Duration);
    }
}
