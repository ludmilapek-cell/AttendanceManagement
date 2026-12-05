using AttendanceManagement.Application.Attendance;
using AttendanceManagement.Application.Time;
using AttendanceManagement.Domain.Attendance;
using AttendanceManagement.Domain.Employees;
using AttendanceManagement.UnitTests.Domain;

namespace AttendanceManagement.UnitTests.Application;

public class AttendanceServiceTests
{
    private static readonly Guid TenantId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private readonly FakeEmployeeRepository _employees = new();
    private readonly FakeShiftRepository _shifts = new();
    private readonly FakeTimeSource _time = new();
    private readonly Employee _employee;
    private readonly AttendanceService _service;

    public AttendanceServiceTests()
    {
        _employee = Employee.Create(TenantId, Guid.NewGuid(), "Anna", null).WithId();
        _employees.Employees[_employee.Id] = _employee;
        _service = new AttendanceService(_employees, _shifts, _time);
    }

    private Shift OpenShift(int hour = 8) => Shift.Open(TenantId, Guid.NewGuid(), Zurich.Timestamp(2026, 12, 4, hour, 0, 1));

    // ---------- Clock in ----------

    [Fact]
    public async Task Clock_in_records_the_provider_time()
    {
        _time.Next.Enqueue(Zurich.Timestamp(2026, 12, 4, 8, 1, 1, "timeapi.io"));

        var result = await _service.ClockInAsync(_employee.Id, default);

        var clockedIn = Assert.IsType<ClockInResult.ClockedIn>(result);
        Assert.Equal(Zurich.At(2026, 12, 4, 8, 1, 1), clockedIn.Shift.ClockInAt);
        Assert.Equal("timeapi.io", clockedIn.Shift.ClockInSource);
        Assert.Single(_shifts.Added);
    }

    [Fact]
    public async Task Clock_in_while_clocked_in_returns_the_open_shift_without_calling_the_time_provider()
    {
        var open = OpenShift();
        _shifts.Open = open;

        var result = await _service.ClockInAsync(_employee.Id, default);

        Assert.Same(open, Assert.IsType<ClockInResult.AlreadyClockedIn>(result).OpenShift);
        Assert.Equal(0, _time.Calls);
        Assert.Empty(_shifts.Added);
    }

    [Fact]
    public async Task Clock_in_of_an_inactive_employee_is_refused_without_calling_the_time_provider()
    {
        _employee.Deactivate();

        Assert.IsType<ClockInResult.EmployeeInactive>(await _service.ClockInAsync(_employee.Id, default));
        Assert.Equal(0, _time.Calls);
    }

    [Fact]
    public async Task Clock_in_of_an_employee_deactivated_during_the_time_call_is_refused_and_nothing_is_written()
    {
        _time.Next.Enqueue(Zurich.Timestamp(2026, 12, 4, 8, 1, 1));
        _time.During = _employee.Deactivate; // an admin deactivates while the provider answers

        Assert.IsType<ClockInResult.EmployeeInactive>(await _service.ClockInAsync(_employee.Id, default));
        Assert.Empty(_shifts.Added);
        Assert.Empty(_shifts.WriteTokens);
    }

    [Fact]
    public async Task Clock_in_of_an_unknown_employee_is_refused()
    {
        Assert.IsType<ClockInResult.EmployeeInactive>(await _service.ClockInAsync(Guid.NewGuid(), default));
    }

    private Shift ClosedShift(int inHour, int outHour, int outMinute = 0)
    {
        var shift = Shift.Open(TenantId, _employee.Id, Zurich.Timestamp(2026, 12, 4, inHour, 0, 1)).WithId();
        Assert.Equal(CloseShiftResult.Closed, shift.Close(Zurich.Timestamp(2026, 12, 4, outHour, outMinute, 1)));
        return shift;
    }

    [Fact]
    public async Task Clock_in_earlier_than_the_previous_clock_out_is_refused_and_nothing_is_written()
    {
        var previous = ClosedShift(8, 12, 30);
        _shifts.Latest = previous;
        _time.Next.Enqueue(Zurich.Timestamp(2026, 12, 4, 12, 29, 1, "time.now"));

        var result = await _service.ClockInAsync(_employee.Id, default);

        Assert.Equal(previous.Id, Assert.IsType<ClockInResult.TimeInconsistent>(result).PreviousShiftId);
        Assert.Equal(1, _time.Calls); // no other provider is asked for a time that "fits" (no time shopping)
        Assert.Empty(_shifts.Added);
        Assert.Empty(_shifts.WriteTokens);
    }

    [Theory]
    [InlineData(30)] // the same instant as the previous clock-out: shifts touch but don't overlap
    [InlineData(31)]
    public async Task Clock_in_at_or_after_the_previous_clock_out_is_recorded(int minute)
    {
        _shifts.Latest = ClosedShift(8, 12, 30);
        _time.Next.Enqueue(Zurich.Timestamp(2026, 12, 4, 12, minute, 1));

        Assert.IsType<ClockInResult.ClockedIn>(await _service.ClockInAsync(_employee.Id, default));
        Assert.Single(_shifts.Added);
    }

    [Fact]
    public async Task When_the_time_provider_fails_nothing_is_written()
    {
        _time.Failure = new TimeSourceUnavailableException("down");

        await Assert.ThrowsAsync<TimeSourceUnavailableException>(() => _service.ClockInAsync(_employee.Id, default));

        Assert.Empty(_shifts.Added);
        Assert.Empty(_shifts.WriteTokens);
    }

    [Fact]
    public async Task Losing_the_race_to_a_concurrent_clock_in_returns_the_winners_shift()
    {
        _time.Next.Enqueue(Zurich.Timestamp(2026, 12, 4, 8, 1, 1));
        _shifts.AddResult = AddShiftResult.OpenShiftExists;
        _shifts.OpenAfterConflict = OpenShift();

        var result = await _service.ClockInAsync(_employee.Id, default);

        Assert.Same(_shifts.OpenAfterConflict, Assert.IsType<ClockInResult.AlreadyClockedIn>(result).OpenShift);
    }

    [Fact]
    public async Task Losing_the_race_to_a_shift_that_was_already_closed_again_is_a_conflict_not_an_error()
    {
        _time.Next.Enqueue(Zurich.Timestamp(2026, 12, 4, 8, 1, 1));
        _shifts.AddResult = AddShiftResult.OpenShiftExists;
        _shifts.OpenAfterConflict = null; // the other device clocked in and out before we could re-read

        var result = await _service.ClockInAsync(_employee.Id, default);

        Assert.Null(Assert.IsType<ClockInResult.AlreadyClockedIn>(result).OpenShift);
    }

    [Fact]
    public async Task The_write_is_not_cancellable_once_a_timestamp_is_held()
    {
        _time.Next.Enqueue(Zurich.Timestamp(2026, 12, 4, 8, 1, 1));
        using var request = new CancellationTokenSource();

        await _service.ClockInAsync(_employee.Id, request.Token);

        Assert.False(Assert.Single(_shifts.WriteTokens).CanBeCanceled);
    }

    // ---------- Clock out ----------

    [Fact]
    public async Task Clock_out_closes_the_open_shift_with_the_provider_time()
    {
        var open = OpenShift();
        _shifts.Open = open;
        _time.Next.Enqueue(Zurich.Timestamp(2026, 12, 4, 16, 0, 1, "timeapi.io"));

        var result = await _service.ClockOutAsync(_employee.Id, default);

        Assert.Same(open, Assert.IsType<ClockOutResult.ClockedOut>(result).Shift);
        Assert.Equal(TimeSpan.FromHours(8), open.Duration);
        Assert.Equal(1, _shifts.Saves);
    }

    [Fact]
    public async Task Clock_out_without_an_open_shift_returns_the_latest_shift_without_calling_the_time_provider()
    {
        _shifts.Latest = OpenShift();

        var result = await _service.ClockOutAsync(_employee.Id, default);

        Assert.Same(_shifts.Latest, Assert.IsType<ClockOutResult.NotClockedIn>(result).LastShift);
        Assert.Equal(0, _time.Calls);
    }

    [Fact]
    public async Task Clock_out_earlier_than_the_clock_in_is_rejected_and_not_saved()
    {
        var open = OpenShift(hour: 8);
        _shifts.Open = open;
        _time.Next.Enqueue(Zurich.Timestamp(2026, 12, 4, 7, 59, 1));

        var result = await _service.ClockOutAsync(_employee.Id, default);

        Assert.IsType<ClockOutResult.TimeInconsistent>(result);
        Assert.True(open.IsOpen);
        Assert.Equal(0, _shifts.Saves);
    }

    [Fact]
    public async Task Losing_the_race_to_a_concurrent_clock_out_returns_not_clocked_in()
    {
        _shifts.Open = OpenShift();
        _shifts.Latest = OpenShift();
        _shifts.SaveResult = SaveShiftResult.ConcurrencyConflict;
        _time.Next.Enqueue(Zurich.Timestamp(2026, 12, 4, 16, 0, 1));

        var result = await _service.ClockOutAsync(_employee.Id, default);

        Assert.Same(_shifts.Latest, Assert.IsType<ClockOutResult.NotClockedIn>(result).LastShift);
    }

    [Fact]
    public async Task Clock_out_time_failure_writes_nothing()
    {
        _shifts.Open = OpenShift();
        _time.Failure = new TimeSourceInvalidResponseException("bad");

        await Assert.ThrowsAsync<TimeSourceInvalidResponseException>(() => _service.ClockOutAsync(_employee.Id, default));

        Assert.Equal(0, _shifts.Saves);
        Assert.True(_shifts.Open!.IsOpen);
    }
}
