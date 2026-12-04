namespace AttendanceManagement.Application.Employees;

/// <summary>An employee as shown to tenant admins (joins the login account and current state).</summary>
public sealed record EmployeeSummary(
    Guid Id,
    Guid UserId,
    string DisplayName,
    string? Email,
    string? EmployeeNumber,
    bool IsActive,
    bool IsAdmin,
    bool IsClockedIn);

/// <summary>Read model of the current tenant's employees.</summary>
public interface IEmployeeDirectory
{
    Task<IReadOnlyList<EmployeeSummary>> ListAsync(bool includeInactive, CancellationToken cancellationToken);

    Task<EmployeeSummary?> GetAsync(Guid employeeId, CancellationToken cancellationToken);
}

public sealed record NewEmployeeAccount(string Email, string DisplayName, string? EmployeeNumber, string InitialPassword, bool IsAdmin);

/// <summary>Login accounts (ASP.NET Core Identity) of the current tenant's employees.</summary>
public interface IEmployeeAccounts
{
    /// <summary>Creates the login, its roles and the employee record of the current tenant atomically.</summary>
    Task<CreateEmployeeAccountResult> CreateAsync(NewEmployeeAccount account, CancellationToken cancellationToken);

    /// <summary>Invalidates the user's existing sign-in cookies (rotates the security stamp).</summary>
    Task InvalidateSessionsAsync(Guid userId, CancellationToken cancellationToken);
}

public abstract record CreateEmployeeAccountResult
{
    private CreateEmployeeAccountResult()
    {
    }

    public sealed record Created(Guid EmployeeId) : CreateEmployeeAccountResult;

    public sealed record EmailTaken : CreateEmployeeAccountResult;

    public sealed record EmployeeNumberTaken : CreateEmployeeAccountResult;

    /// <summary>Identity rejected the email or password. Keys are request field names ("email", "initialPassword").</summary>
    public sealed record Invalid(IReadOnlyDictionary<string, string[]> Errors) : CreateEmployeeAccountResult;
}
