using AttendanceManagement.Application.Employees;
using AttendanceManagement.Domain.Attendance;
using AttendanceManagement.Domain.Employees;
using AttendanceManagement.UnitTests.Domain;

namespace AttendanceManagement.UnitTests.Application;

public class EmployeeAdminServiceTests
{
    private static readonly Guid TenantId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private readonly FakeEmployeeRepository _employees = new();
    private readonly FakeShiftRepository _shifts = new();
    private readonly FakeAccounts _accounts = new();
    private readonly Employee _employee = Employee.Create(TenantId, Guid.NewGuid(), "Anna", null).WithId();
    private readonly EmployeeAdminService _service;

    public EmployeeAdminServiceTests()
    {
        _employees.Employees[_employee.Id] = _employee;
        _service = new EmployeeAdminService(_employees, _shifts, new EmptyDirectory(), _accounts);
    }

    [Fact]
    public async Task Deactivation_saves_and_invalidates_existing_sessions()
    {
        var result = await _service.DeactivateAsync(_employee.Id, actingUserId: Guid.NewGuid(), default);

        Assert.Equal(ChangeEmployeeStateResult.Done, result);
        Assert.False(_employee.IsActive);
        Assert.Equal(1, _employees.Saves);
        Assert.Equal([_employee.UserId], _accounts.InvalidatedUsers);
    }

    [Fact]
    public async Task Admins_cannot_deactivate_themselves()
    {
        var result = await _service.DeactivateAsync(_employee.Id, actingUserId: _employee.UserId, default);

        Assert.Equal(ChangeEmployeeStateResult.CannotDeactivateSelf, result);
        Assert.True(_employee.IsActive);
    }

    [Fact]
    public async Task An_employee_with_an_open_shift_cannot_be_deactivated()
    {
        _shifts.Open = Shift.Open(TenantId, Guid.NewGuid(), Zurich.Timestamp(2026, 12, 4, 8, 0, 1));

        var result = await _service.DeactivateAsync(_employee.Id, Guid.NewGuid(), default);

        Assert.Equal(ChangeEmployeeStateResult.HasOpenShift, result);
        Assert.True(_employee.IsActive);
        Assert.Empty(_accounts.InvalidatedUsers);
    }

    [Fact]
    public async Task A_clock_in_that_lands_during_deactivation_undoes_it_so_the_shift_can_be_closed()
    {
        var raced = Shift.Open(TenantId, _employee.Id, Zurich.Timestamp(2026, 12, 4, 8, 0, 1));
        _shifts.OpenSequence.Enqueue(null);  // first check: nothing open yet
        _shifts.OpenSequence.Enqueue(raced); // after saving: the concurrent clock-in's shift is there

        var result = await _service.DeactivateAsync(_employee.Id, Guid.NewGuid(), default);

        Assert.Equal(ChangeEmployeeStateResult.HasOpenShift, result);
        Assert.True(_employee.IsActive);
        Assert.Equal(2, _employees.Saves);
        Assert.Empty(_accounts.InvalidatedUsers);
    }

    [Fact]
    public async Task Unknown_employee_is_not_found()
    {
        Assert.Equal(ChangeEmployeeStateResult.NotFound, await _service.DeactivateAsync(Guid.NewGuid(), Guid.NewGuid(), default));
        Assert.Equal(ChangeEmployeeStateResult.NotFound, await _service.ActivateAsync(Guid.NewGuid(), default));
    }

    [Fact]
    public async Task Create_with_an_invalid_name_is_rejected_before_creating_an_account()
    {
        var result = await _service.CreateAsync(new NewEmployeeAccount("a@b.test", "  ", null, "Password-123", false), default);

        var invalid = Assert.IsType<CreateEmployeeResult.Invalid>(result);
        Assert.True(invalid.Errors.ContainsKey("displayName"));
        Assert.Equal(0, _accounts.Creates);
    }

    [Fact]
    public async Task Update_maps_a_duplicate_employee_number()
    {
        _employees.SaveResult = SaveEmployeeResult.EmployeeNumberTaken;

        var result = await _service.UpdateAsync(_employee.Id, "Anna", "E-1", default);

        Assert.IsType<UpdateEmployeeResult.EmployeeNumberTaken>(result);
    }

    private sealed class FakeAccounts : IEmployeeAccounts
    {
        public List<Guid> InvalidatedUsers { get; } = new();

        public int Creates { get; private set; }

        public Task<CreateEmployeeAccountResult> CreateAsync(NewEmployeeAccount account, CancellationToken cancellationToken)
        {
            Creates++;
            return Task.FromResult<CreateEmployeeAccountResult>(new CreateEmployeeAccountResult.EmailTaken());
        }

        public Task InvalidateSessionsAsync(Guid userId, CancellationToken cancellationToken)
        {
            InvalidatedUsers.Add(userId);
            return Task.CompletedTask;
        }
    }

    private sealed class EmptyDirectory : IEmployeeDirectory
    {
        public Task<IReadOnlyList<EmployeeSummary>> ListAsync(bool includeInactive, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<EmployeeSummary>>([]);

        public Task<EmployeeSummary?> GetAsync(Guid employeeId, CancellationToken cancellationToken) =>
            Task.FromResult<EmployeeSummary?>(null);
    }
}
