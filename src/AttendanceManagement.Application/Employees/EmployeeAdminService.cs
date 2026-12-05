using AttendanceManagement.Application.Attendance;
using AttendanceManagement.Domain.Attendance;
using AttendanceManagement.Domain.Employees;

namespace AttendanceManagement.Application.Employees;

/// <summary>Employee management by tenant admins. Everything is scoped to the admin's tenant by persistence.</summary>
public sealed class EmployeeAdminService(
    IEmployeeRepository employees,
    IShiftRepository shifts,
    IEmployeeDirectory directory,
    IEmployeeAccounts accounts)
{
    public Task<IReadOnlyList<EmployeeSummary>> ListAsync(bool includeInactive, CancellationToken cancellationToken) =>
        directory.ListAsync(includeInactive, cancellationToken);

    public Task<EmployeeSummary?> GetAsync(Guid employeeId, CancellationToken cancellationToken) =>
        directory.GetAsync(employeeId, cancellationToken);

    public async Task<CreateEmployeeResult> CreateAsync(NewEmployeeAccount request, CancellationToken cancellationToken)
    {
        if (ValidationErrors(() => Employee.ValidateDetails(request.DisplayName, request.EmployeeNumber)) is { } errors)
        {
            return new CreateEmployeeResult.Invalid(errors);
        }

        return await accounts.CreateAsync(request, cancellationToken) switch
        {
            CreateEmployeeAccountResult.Created created =>
                new CreateEmployeeResult.Created((await directory.GetAsync(created.EmployeeId, cancellationToken))!),
            CreateEmployeeAccountResult.EmailTaken => new CreateEmployeeResult.EmailTaken(),
            CreateEmployeeAccountResult.EmployeeNumberTaken => new CreateEmployeeResult.EmployeeNumberTaken(),
            CreateEmployeeAccountResult.Invalid invalid => new CreateEmployeeResult.Invalid(invalid.Errors),
            _ => throw new InvalidOperationException("Unknown account result."),
        };
    }

    public async Task<UpdateEmployeeResult> UpdateAsync(
        Guid employeeId, string displayName, string? employeeNumber, CancellationToken cancellationToken)
    {
        var employee = await employees.FindAsync(employeeId, cancellationToken);
        if (employee is null)
        {
            return new UpdateEmployeeResult.NotFound();
        }

        if (ValidationErrors(() => employee.UpdateDetails(displayName, employeeNumber)) is { } errors)
        {
            return new UpdateEmployeeResult.Invalid(errors);
        }

        return await employees.SaveAsync(employee, cancellationToken) switch
        {
            SaveEmployeeResult.Saved => new UpdateEmployeeResult.Updated((await directory.GetAsync(employeeId, cancellationToken))!),
            _ => new UpdateEmployeeResult.EmployeeNumberTaken(),
        };
    }

    /// <summary>
    /// Deactivates an employee: not oneself, and not while a shift is open (analysis A10; a forgotten clock-out
    /// must be resolved first). Existing sessions are invalidated so the change takes effect within minutes.
    /// </summary>
    /// <remarks>
    /// A clock-in that was waiting for the time provider can insert its shift after the first open-shift check.
    /// So the check is repeated after saving: if a shift is open now, the deactivation is undone and reported as
    /// <see cref="ChangeEmployeeStateResult.HasOpenShift"/>, and the employee can still clock out. The clock-in
    /// side re-checks <c>IsActive</c> before its insert, which leaves only a window of milliseconds.
    /// </remarks>
    public async Task<ChangeEmployeeStateResult> DeactivateAsync(Guid employeeId, Guid actingUserId, CancellationToken cancellationToken)
    {
        var employee = await employees.FindAsync(employeeId, cancellationToken);
        if (employee is null)
        {
            return ChangeEmployeeStateResult.NotFound;
        }

        if (employee.UserId == actingUserId)
        {
            return ChangeEmployeeStateResult.CannotDeactivateSelf;
        }

        if (await shifts.FindOpenAsync(employeeId, cancellationToken) is not null)
        {
            return ChangeEmployeeStateResult.HasOpenShift;
        }

        if (employee.IsActive)
        {
            employee.Deactivate();
            await employees.SaveAsync(employee, cancellationToken);

            if (await shifts.FindOpenAsync(employeeId, CancellationToken.None) is not null)
            {
                employee.Activate();
                await employees.SaveAsync(employee, CancellationToken.None);
                return ChangeEmployeeStateResult.HasOpenShift;
            }

            await accounts.InvalidateSessionsAsync(employee.UserId, cancellationToken);
        }

        return ChangeEmployeeStateResult.Done;
    }

    public async Task<ChangeEmployeeStateResult> ActivateAsync(Guid employeeId, CancellationToken cancellationToken)
    {
        var employee = await employees.FindAsync(employeeId, cancellationToken);
        if (employee is null)
        {
            return ChangeEmployeeStateResult.NotFound;
        }

        if (!employee.IsActive)
        {
            employee.Activate();
            await employees.SaveAsync(employee, cancellationToken);
        }

        return ChangeEmployeeStateResult.Done;
    }

    /// <summary>
    /// Shifts of the tenant (optionally of one employee) with the employees' names, newest first. Open shifts that
    /// started before the range are included, so a forgotten clock-out is never hidden from the admin.
    /// </summary>
    public async Task<AdminShiftsResult> ListShiftsAsync(Guid? employeeId, ZurichDateRange range, CancellationToken cancellationToken)
    {
        if (employeeId is { } id && await directory.GetAsync(id, cancellationToken) is null)
        {
            return new AdminShiftsResult.EmployeeNotFound();
        }

        var names = (await directory.ListAsync(includeInactive: true, cancellationToken)).ToDictionary(e => e.Id, e => e.DisplayName);
        var items = await shifts.ListAsync(employeeId, range.Start, range.End, includeOpenFromEarlier: true, cancellationToken);
        return new AdminShiftsResult.Found(items.Select(s => (s, names.GetValueOrDefault(s.EmployeeId, "?"))).ToList());
    }

    private static IReadOnlyDictionary<string, string[]>? ValidationErrors(Action validate)
    {
        try
        {
            validate();
            return null;
        }
        catch (ArgumentException ex)
        {
            var field = ex.ParamName ?? "request";
            var message = ex.Message.Split(" (Parameter", 2)[0];
            return new Dictionary<string, string[]> { [field] = [message] };
        }
    }
}

public abstract record CreateEmployeeResult
{
    private CreateEmployeeResult()
    {
    }

    public sealed record Created(EmployeeSummary Employee) : CreateEmployeeResult;

    public sealed record EmailTaken : CreateEmployeeResult;

    public sealed record EmployeeNumberTaken : CreateEmployeeResult;

    public sealed record Invalid(IReadOnlyDictionary<string, string[]> Errors) : CreateEmployeeResult;
}

public abstract record UpdateEmployeeResult
{
    private UpdateEmployeeResult()
    {
    }

    public sealed record Updated(EmployeeSummary Employee) : UpdateEmployeeResult;

    public sealed record NotFound : UpdateEmployeeResult;

    public sealed record EmployeeNumberTaken : UpdateEmployeeResult;

    public sealed record Invalid(IReadOnlyDictionary<string, string[]> Errors) : UpdateEmployeeResult;
}

public enum ChangeEmployeeStateResult
{
    Done,
    NotFound,
    HasOpenShift,
    CannotDeactivateSelf,
}

public abstract record AdminShiftsResult
{
    private AdminShiftsResult()
    {
    }

    public sealed record Found(IReadOnlyList<(Shift Shift, string EmployeeName)> Items) : AdminShiftsResult;

    public sealed record EmployeeNotFound : AdminShiftsResult;
}
