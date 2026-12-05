using AttendanceManagement.Api.Attendance;
using AttendanceManagement.Api.Auth;
using AttendanceManagement.Api.Errors;
using AttendanceManagement.Application.Attendance;
using AttendanceManagement.Application.Employees;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AttendanceManagement.Api.Admin;

/// <summary>Shifts of the admin's tenant. An employee id of another tenant is 404.</summary>
[ApiController]
[Route("api/admin/shifts")]
[Authorize(Policy = AuthPolicies.TenantAdmin)]
public sealed class AdminShiftsController(EmployeeAdminService service, ShiftMapper mapper) : ControllerBase
{
    /// <summary>Shifts that started in the range, plus open shifts that started before it (forgotten clock-outs).</summary>
    [HttpGet]
    public async Task<IResult> ListAsync(DateOnly? from, DateOnly? to, Guid? employeeId, CancellationToken cancellationToken)
    {
        if (DateRangeQuery.Parse(from, to) is not ZurichDateRangeResult.Valid valid)
        {
            return DateRangeQuery.Problem(from, to);
        }

        return await service.ListShiftsAsync(employeeId, valid.Range, cancellationToken) switch
        {
            AdminShiftsResult.Found found => TypedResults.Ok(new AdminShiftsResponse(
                found.Items.Select(i => mapper.ToAdminDto(i.Shift, i.EmployeeName)).ToList())),
            _ => ApiProblems.NotFound(),
        };
    }
}
