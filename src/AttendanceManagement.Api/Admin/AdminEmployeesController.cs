using AttendanceManagement.Api.Auth;
using AttendanceManagement.Api.Errors;
using AttendanceManagement.Application.Employees;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AttendanceManagement.Api.Admin;

/// <summary>Employee management, scoped to the admin's tenant. Other tenants' employees are 404.</summary>
[ApiController]
[Route("api/admin/employees")]
[Authorize(Policy = AuthPolicies.TenantAdmin)]
public sealed class AdminEmployeesController(EmployeeAdminService service) : ControllerBase
{
    [HttpGet]
    public async Task<IResult> ListAsync(bool? includeInactive, CancellationToken cancellationToken) =>
        TypedResults.Ok(new EmployeesResponse((await service.ListAsync(includeInactive ?? false, cancellationToken)).Select(ToDto).ToList()));

    [HttpGet("{id:guid}")]
    public async Task<IResult> GetAsync(Guid id, CancellationToken cancellationToken) =>
        await service.GetAsync(id, cancellationToken) is { } e ? TypedResults.Ok(ToDto(e)) : ApiProblems.NotFound();

    [HttpPost]
    public async Task<IResult> CreateAsync(CreateEmployeeRequest request, CancellationToken cancellationToken)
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
            new NewEmployeeAccount(request.Email!, request.DisplayName!, request.EmployeeNumber, request.InitialPassword!, request.IsAdmin),
            cancellationToken);

        return result switch
        {
            CreateEmployeeResult.Created c => TypedResults.Created($"/api/admin/employees/{c.Employee.Id}", ToDto(c.Employee)),
            CreateEmployeeResult.EmailTaken => ApiProblems.Problem(StatusCodes.Status409Conflict, "email_taken", "This email is already in use."),
            CreateEmployeeResult.EmployeeNumberTaken => EmployeeNumberTaken(),
            CreateEmployeeResult.Invalid i => ApiProblems.Validation(i.Errors),
            _ => throw new InvalidOperationException("Unknown create result."),
        };
    }

    [HttpPut("{id:guid}")]
    public async Task<IResult> UpdateAsync(Guid id, UpdateEmployeeRequest request, CancellationToken cancellationToken) =>
        await service.UpdateAsync(id, request.DisplayName ?? string.Empty, request.EmployeeNumber, cancellationToken) switch
        {
            UpdateEmployeeResult.Updated u => TypedResults.Ok(ToDto(u.Employee)),
            UpdateEmployeeResult.NotFound => ApiProblems.NotFound(),
            UpdateEmployeeResult.EmployeeNumberTaken => EmployeeNumberTaken(),
            UpdateEmployeeResult.Invalid i => ApiProblems.Validation(i.Errors),
            _ => throw new InvalidOperationException("Unknown update result."),
        };

    [HttpPost("{id:guid}/deactivate")]
    public async Task<IResult> DeactivateAsync(Guid id, CancellationToken cancellationToken) =>
        StateChange(await service.DeactivateAsync(id, User.GetUserId(), cancellationToken));

    [HttpPost("{id:guid}/activate")]
    public async Task<IResult> ActivateAsync(Guid id, CancellationToken cancellationToken) =>
        StateChange(await service.ActivateAsync(id, cancellationToken));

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
