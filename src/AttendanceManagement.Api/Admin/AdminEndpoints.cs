using AttendanceManagement.Api.Attendance;
using AttendanceManagement.Api.Auth;
using AttendanceManagement.Api.Errors;
using AttendanceManagement.Application.Attendance;
using AttendanceManagement.Application.Employees;

namespace AttendanceManagement.Api.Admin;

/// <summary>Tenant administration. Scoped to the admin's tenant; other tenants' resources are 404.</summary>
internal static class AdminEndpoints
{
    public sealed record EmployeeDto(Guid Id, string DisplayName, string? Email, string? EmployeeNumber, bool IsActive, bool IsAdmin, bool IsClockedIn);

    public sealed record EmployeesResponse(IReadOnlyList<EmployeeDto> Items);

    public sealed record CreateEmployeeRequest(string? Email, string? DisplayName, string? EmployeeNumber, string? InitialPassword, bool IsAdmin);

    public sealed record UpdateEmployeeRequest(string? DisplayName, string? EmployeeNumber);

    public sealed record AdminShiftsResponse(IReadOnlyList<AdminShiftDto> Items);

    public static void MapAdminEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/admin").RequireAuthorization(AuthPolicies.TenantAdmin);

        group.MapGet("/employees", async (bool? includeInactive, EmployeeAdminService service, CancellationToken ct) =>
            TypedResults.Ok(new EmployeesResponse((await service.ListAsync(includeInactive ?? false, ct)).Select(ToDto).ToList())));

        group.MapGet("/employees/{id:guid}", async (Guid id, EmployeeAdminService service, CancellationToken ct) =>
            await service.GetAsync(id, ct) is { } e ? Results.Ok(ToDto(e)) : ApiProblems.NotFound());

        group.MapPost("/employees", CreateAsync);
        group.MapPut("/employees/{id:guid}", UpdateAsync);

        group.MapPost("/employees/{id:guid}/deactivate", async (Guid id, HttpContext http, EmployeeAdminService service, CancellationToken ct) =>
            StateChange(await service.DeactivateAsync(id, http.User.GetUserId(), ct)));

        group.MapPost("/employees/{id:guid}/activate", async (Guid id, EmployeeAdminService service, CancellationToken ct) =>
            StateChange(await service.ActivateAsync(id, ct)));

        group.MapGet("/shifts", async (DateOnly? from, DateOnly? to, Guid? employeeId, EmployeeAdminService service,
            ShiftMapper mapper, CancellationToken ct) =>
        {
            if (AttendanceEndpoints.ParseRange(from, to) is not ZurichDateRangeResult.Valid valid)
            {
                return AttendanceEndpoints.RangeProblem(from, to);
            }

            return await service.ListShiftsAsync(employeeId, valid.Range, ct) switch
            {
                AdminShiftsResult.Found found => Results.Ok(new AdminShiftsResponse(
                    found.Items.Select(i => mapper.ToAdminDto(i.Shift, i.EmployeeName)).ToList())),
                _ => ApiProblems.NotFound(),
            };
        });
    }

    private static async Task<IResult> CreateAsync(CreateEmployeeRequest request, EmployeeAdminService service, CancellationToken ct)
    {
        var missing = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(request.Email)) missing["email"] = ["Email is required."];
        if (string.IsNullOrWhiteSpace(request.DisplayName)) missing["displayName"] = ["Display name is required."];
        if (string.IsNullOrEmpty(request.InitialPassword)) missing["initialPassword"] = ["An initial password is required."];
        if (missing.Count > 0)
        {
            return ApiProblems.Validation(missing);
        }

        var result = await service.CreateAsync(
            new NewEmployeeAccount(request.Email!, request.DisplayName!, request.EmployeeNumber, request.InitialPassword!, request.IsAdmin), ct);

        return result switch
        {
            CreateEmployeeResult.Created c => TypedResults.Created($"/api/admin/employees/{c.Employee.Id}", ToDto(c.Employee)),
            CreateEmployeeResult.EmailTaken => ApiProblems.Problem(StatusCodes.Status409Conflict, "email_taken", "This email is already in use."),
            CreateEmployeeResult.EmployeeNumberTaken => EmployeeNumberTaken(),
            CreateEmployeeResult.Invalid i => ApiProblems.Validation(i.Errors),
            _ => throw new InvalidOperationException("Unknown create result."),
        };
    }

    private static async Task<IResult> UpdateAsync(Guid id, UpdateEmployeeRequest request, EmployeeAdminService service, CancellationToken ct) =>
        await service.UpdateAsync(id, request.DisplayName ?? string.Empty, request.EmployeeNumber, ct) switch
        {
            UpdateEmployeeResult.Updated u => Results.Ok(ToDto(u.Employee)),
            UpdateEmployeeResult.NotFound => ApiProblems.NotFound(),
            UpdateEmployeeResult.EmployeeNumberTaken => EmployeeNumberTaken(),
            UpdateEmployeeResult.Invalid i => ApiProblems.Validation(i.Errors),
            _ => throw new InvalidOperationException("Unknown update result."),
        };

    private static IResult StateChange(ChangeEmployeeStateResult result) => result switch
    {
        ChangeEmployeeStateResult.Done => TypedResults.NoContent(),
        ChangeEmployeeStateResult.NotFound => ApiProblems.NotFound(),
        ChangeEmployeeStateResult.HasOpenShift => ApiProblems.Problem(StatusCodes.Status409Conflict, "employee_has_open_shift",
            "The employee is clocked in.", "Resolve the open shift before deactivating the employee."),
        ChangeEmployeeStateResult.CannotDeactivateSelf => ApiProblems.Problem(StatusCodes.Status409Conflict, "cannot_deactivate_self",
            "You can't deactivate your own account."),
        _ => throw new InvalidOperationException("Unknown state change result."),
    };

    private static IResult EmployeeNumberTaken() =>
        ApiProblems.Problem(StatusCodes.Status409Conflict, "employee_number_taken", "This employee number is already in use.");

    private static EmployeeDto ToDto(EmployeeSummary e) =>
        new(e.Id, e.DisplayName, e.Email, e.EmployeeNumber, e.IsActive, e.IsAdmin, e.IsClockedIn);
}
