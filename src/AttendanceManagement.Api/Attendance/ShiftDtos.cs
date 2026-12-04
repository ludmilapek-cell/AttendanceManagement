using AttendanceManagement.Domain.Attendance;
using Microsoft.Extensions.Options;

namespace AttendanceManagement.Api.Attendance;

/// <summary>A shift as returned by the API. Times keep the provider's Zurich offset (ISO-8601).</summary>
public sealed record ShiftDto(
    Guid Id,
    DateTimeOffset ClockInAt,
    string ClockInSource,
    DateTimeOffset? ClockOutAt,
    string? ClockOutSource,
    long? DurationSeconds,
    bool IsOpen,
    bool IsOverdue);

public sealed record AdminShiftDto(
    Guid Id,
    Guid EmployeeId,
    string EmployeeName,
    DateTimeOffset ClockInAt,
    string ClockInSource,
    DateTimeOffset? ClockOutAt,
    string? ClockOutSource,
    long? DurationSeconds,
    bool IsOpen,
    bool IsOverdue);

/// <summary>
/// Maps shifts to DTOs. <see cref="ShiftDto.IsOverdue"/> needs "now": it uses the injected
/// <see cref="TimeProvider"/> and is display-only, never persisted and never used for a punch (design D11).
/// </summary>
public sealed class ShiftMapper(TimeProvider timeProvider, IOptions<AttendanceOptions> options)
{
    public ShiftDto ToDto(Shift shift) => new(
        shift.Id,
        shift.ClockInAt,
        shift.ClockInSource,
        shift.ClockOutAt,
        shift.ClockOutSource,
        DurationSeconds(shift),
        shift.IsOpen,
        IsOverdue(shift));

    public AdminShiftDto ToAdminDto(Shift shift, string employeeName) => new(
        shift.Id,
        shift.EmployeeId,
        employeeName,
        shift.ClockInAt,
        shift.ClockInSource,
        shift.ClockOutAt,
        shift.ClockOutSource,
        DurationSeconds(shift),
        shift.IsOpen,
        IsOverdue(shift));

    private static long? DurationSeconds(Shift shift) => shift.Duration is { } d ? (long)d.TotalSeconds : null;

    private bool IsOverdue(Shift shift) =>
        shift.IsOpen && timeProvider.GetUtcNow() - shift.ClockInAt > TimeSpan.FromHours(options.Value.OverdueAfterHours);
}
