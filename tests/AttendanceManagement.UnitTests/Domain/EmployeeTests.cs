using AttendanceManagement.Domain.Employees;

namespace AttendanceManagement.UnitTests.Domain;

public class EmployeeTests
{
    private static readonly Guid TenantId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid UserId = Guid.Parse("33333333-3333-3333-3333-333333333333");

    [Fact]
    public void Create_trims_values_and_starts_active()
    {
        var employee = Employee.Create(TenantId, UserId, "  Anna Muster  ", "  E-042 ");

        Assert.Equal(TenantId, employee.TenantId);
        Assert.Equal(UserId, employee.UserId);
        Assert.Equal("Anna Muster", employee.DisplayName);
        Assert.Equal("E-042", employee.EmployeeNumber);
        Assert.True(employee.IsActive);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Blank_employee_number_is_stored_as_null(string? employeeNumber)
    {
        Assert.Null(Employee.Create(TenantId, UserId, "Anna", employeeNumber).EmployeeNumber);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Display_name_is_required(string displayName)
    {
        Assert.Throws<ArgumentException>(() => Employee.Create(TenantId, UserId, displayName, null));
    }

    [Fact]
    public void Overlong_values_are_rejected()
    {
        Assert.Throws<ArgumentException>(() =>
            Employee.Create(TenantId, UserId, new string('a', Employee.DisplayNameMaxLength + 1), null));
        Assert.Throws<ArgumentException>(() =>
            Employee.Create(TenantId, UserId, "Anna", new string('1', Employee.EmployeeNumberMaxLength + 1)));
    }

    [Fact]
    public void Tenant_and_user_are_required()
    {
        Assert.Throws<ArgumentException>(() => Employee.Create(Guid.Empty, UserId, "Anna", null));
        Assert.Throws<ArgumentException>(() => Employee.Create(TenantId, Guid.Empty, "Anna", null));
    }

    [Fact]
    public void Update_details_validates_and_replaces_values()
    {
        var employee = Employee.Create(TenantId, UserId, "Anna", "E-1");

        employee.UpdateDetails(" Anna Muster ", null);

        Assert.Equal("Anna Muster", employee.DisplayName);
        Assert.Null(employee.EmployeeNumber);
        Assert.Throws<ArgumentException>(() => employee.UpdateDetails(" ", null));
    }

    [Fact]
    public void Can_be_deactivated_and_reactivated()
    {
        var employee = Employee.Create(TenantId, UserId, "Anna", null);

        employee.Deactivate();
        Assert.False(employee.IsActive);

        employee.Activate();
        Assert.True(employee.IsActive);
    }
}
