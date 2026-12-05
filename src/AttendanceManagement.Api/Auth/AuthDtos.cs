namespace AttendanceManagement.Api.Auth;

public sealed record LoginRequest(string? Email, string? Password);

public sealed record TenantDto(Guid Id, string Name, string TimeZoneId);

public sealed record MeResponse(Guid UserId, string? Email, string? DisplayName, IReadOnlyList<string> Roles, Guid? EmployeeId, TenantDto Tenant);
