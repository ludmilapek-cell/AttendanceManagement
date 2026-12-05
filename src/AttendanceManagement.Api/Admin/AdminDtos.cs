using AttendanceManagement.Api.Attendance;

namespace AttendanceManagement.Api.Admin;

public sealed record EmployeeDto(Guid Id, string DisplayName, string? Email, string? EmployeeNumber, bool IsActive, bool IsAdmin, bool IsClockedIn);

public sealed record EmployeesResponse(IReadOnlyList<EmployeeDto> Items);

public sealed record CreateEmployeeRequest(string? Email, string? DisplayName, string? EmployeeNumber, string? InitialPassword, bool IsAdmin);

public sealed record UpdateEmployeeRequest(string? DisplayName, string? EmployeeNumber);

public sealed record AdminShiftsResponse(IReadOnlyList<AdminShiftDto> Items);
