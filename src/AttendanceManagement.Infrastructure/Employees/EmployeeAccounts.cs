using AttendanceManagement.Application.Accounts;
using AttendanceManagement.Application.Employees;
using AttendanceManagement.Application.Tenancy;
using AttendanceManagement.Domain.Employees;
using AttendanceManagement.Infrastructure.Persistence;
using AttendanceManagement.Infrastructure.Persistence.Identity;
using AttendanceManagement.Infrastructure.Persistence.Repositories;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace AttendanceManagement.Infrastructure.Employees;

/// <summary>Creates employees with their Identity login in the current tenant, in one transaction.</summary>
internal sealed class EmployeeAccounts(
    AttendanceDbContext db,
    UserManager<ApplicationUser> userManager,
    ITenantContext tenantContext) : IEmployeeAccounts
{
    public async Task<CreateEmployeeAccountResult> CreateAsync(NewEmployeeAccount account, CancellationToken cancellationToken)
    {
        var tenantId = tenantContext.TenantId ?? throw new InvalidOperationException("Creating an employee requires a tenant context.");

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var user = new ApplicationUser { TenantId = tenantId, UserName = account.Email.Trim(), Email = account.Email.Trim() };
        IdentityResult created;
        try
        {
            created = await userManager.CreateAsync(user, account.InitialPassword);
        }
        catch (DbUpdateException ex) when (SqlServerErrors.IsUniqueViolation(ex, "EmailIndex") ||
                                           SqlServerErrors.IsUniqueViolation(ex, "UserNameIndex"))
        {
            return new CreateEmployeeAccountResult.EmailTaken(); // lost a race with a concurrent create
        }

        if (!created.Succeeded)
        {
            return MapIdentityErrors(created);
        }

        var roles = account.IsAdmin ? new[] { AppRoles.Employee, AppRoles.TenantAdmin } : [AppRoles.Employee];
        var rolesAdded = await userManager.AddToRolesAsync(user, roles);
        if (!rolesAdded.Succeeded)
        {
            throw new InvalidOperationException($"Assigning roles failed: {Describe(rolesAdded)}");
        }

        var employee = Employee.Create(tenantId, user.Id, account.DisplayName, account.EmployeeNumber);
        db.Employees.Add(employee);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (SqlServerErrors.IsUniqueViolation(ex, EmployeeRepository.EmployeeNumberIndex))
        {
            return new CreateEmployeeAccountResult.EmployeeNumberTaken(); // transaction rolls back on dispose
        }

        await transaction.CommitAsync(cancellationToken);
        return new CreateEmployeeAccountResult.Created(employee.Id);
    }

    public async Task InvalidateSessionsAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await userManager.FindByIdAsync(userId.ToString())
            ?? throw new InvalidOperationException("User not found.");
        var result = await userManager.UpdateSecurityStampAsync(user);
        if (!result.Succeeded)
        {
            throw new InvalidOperationException($"Rotating the security stamp failed: {Describe(result)}");
        }
    }

    private static CreateEmployeeAccountResult MapIdentityErrors(IdentityResult result)
    {
        if (result.Errors.Any(e => e.Code is nameof(IdentityErrorDescriber.DuplicateEmail) or nameof(IdentityErrorDescriber.DuplicateUserName)))
        {
            return new CreateEmployeeAccountResult.EmailTaken();
        }

        var errors = result.Errors
            .GroupBy(e => e.Code.StartsWith("Password", StringComparison.Ordinal) ? "initialPassword" : "email")
            .ToDictionary(g => g.Key, g => g.Select(e => e.Description).ToArray());
        return new CreateEmployeeAccountResult.Invalid(errors);
    }

    private static string Describe(IdentityResult result) => string.Join("; ", result.Errors.Select(e => e.Code));
}
