namespace AttendanceManagement.Domain.Employees;

/// <summary>A person in a tenant who can clock in and out. Linked 1:1 to a login account.</summary>
public sealed class Employee : ITenantOwned
{
    public const int DisplayNameMaxLength = 200;
    public const int EmployeeNumberMaxLength = 50;

    private Employee()
    {
        DisplayName = string.Empty;
    }

    /// <summary>Assigned by persistence when the employee is first saved.</summary>
    public Guid Id { get; private set; }

    public Guid TenantId { get; private set; }

    /// <summary>The login account (ASP.NET Core Identity user) of this employee.</summary>
    public Guid UserId { get; private set; }

    public string DisplayName { get; private set; }

    /// <summary>Optional payroll reference, unique within the tenant.</summary>
    public string? EmployeeNumber { get; private set; }

    public bool IsActive { get; private set; }

    public static Employee Create(Guid tenantId, Guid userId, string displayName, string? employeeNumber) => new()
    {
        TenantId = Guard.RequiredId(tenantId, nameof(tenantId)),
        UserId = Guard.RequiredId(userId, nameof(userId)),
        DisplayName = Guard.RequiredText(displayName, DisplayNameMaxLength, nameof(displayName)),
        EmployeeNumber = Guard.OptionalText(employeeNumber, EmployeeNumberMaxLength, nameof(employeeNumber)),
        IsActive = true,
    };

    /// <summary>Validates and normalises employee details without creating an employee.</summary>
    /// <exception cref="ArgumentException">A value is invalid; <see cref="ArgumentException.ParamName"/> names it.</exception>
    public static (string DisplayName, string? EmployeeNumber) ValidateDetails(string displayName, string? employeeNumber) =>
        (Guard.RequiredText(displayName, DisplayNameMaxLength, nameof(displayName)),
         Guard.OptionalText(employeeNumber, EmployeeNumberMaxLength, nameof(employeeNumber)));

    public void UpdateDetails(string displayName, string? employeeNumber)
    {
        DisplayName = Guard.RequiredText(displayName, DisplayNameMaxLength, nameof(displayName));
        EmployeeNumber = Guard.OptionalText(employeeNumber, EmployeeNumberMaxLength, nameof(employeeNumber));
    }

    /// <summary>
    /// Deactivates the employee. The rule "not while a shift is open" (analysis A10) needs the shift data,
    /// so the use case enforces it before calling this.
    /// </summary>
    public void Deactivate() => IsActive = false;

    public void Activate() => IsActive = true;
}
