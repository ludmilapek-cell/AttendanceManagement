using AttendanceManagement.Application.Attendance;
using AttendanceManagement.Application.Employees;
using AttendanceManagement.Application.Time;
using AttendanceManagement.Domain.Attendance;
using AttendanceManagement.Domain.Employees;
using AttendanceManagement.Domain.Time;

namespace AttendanceManagement.UnitTests.Application;

internal sealed class FakeTimeSource : IZurichTimeSource
{
    public Queue<ZurichTimestamp> Next { get; } = new();

    public Exception? Failure { get; set; }

    public int Calls { get; private set; }

    /// <summary>Runs while the "time call" is in flight, to simulate a concurrent change.</summary>
    public Action? During { get; set; }

    public Task<ZurichTimestamp> GetCurrentAsync(CancellationToken cancellationToken)
    {
        Calls++;
        During?.Invoke();
        return Failure is not null ? Task.FromException<ZurichTimestamp>(Failure) : Task.FromResult(Next.Dequeue());
    }
}

internal sealed class FakeEmployeeRepository : IEmployeeRepository
{
    public Dictionary<Guid, Employee> Employees { get; } = new();

    public int Saves { get; private set; }

    public SaveEmployeeResult SaveResult { get; set; } = SaveEmployeeResult.Saved;

    public Task<Employee?> FindAsync(Guid employeeId, CancellationToken cancellationToken) =>
        Task.FromResult(Employees.Values.SingleOrDefault(e => e.Id == employeeId));

    public Task<bool> IsActiveAsync(Guid employeeId, CancellationToken cancellationToken) =>
        Task.FromResult(Employees.TryGetValue(employeeId, out var e) && e.IsActive);

    public Task<SaveEmployeeResult> SaveAsync(Employee employee, CancellationToken cancellationToken)
    {
        Saves++;
        return Task.FromResult(SaveResult);
    }
}

internal sealed class FakeShiftRepository : IShiftRepository
{
    public Shift? Open { get; set; }

    /// <summary>Open shifts returned by successive <see cref="FindOpenAsync"/> calls; <see cref="Open"/> once empty.</summary>
    public Queue<Shift?> OpenSequence { get; } = new();

    public Shift? Latest { get; set; }

    public List<Shift> Added { get; } = new();

    public AddShiftResult AddResult { get; set; } = AddShiftResult.Added;

    /// <summary>The open shift that "a concurrent request" created when <see cref="AddResult"/> is a conflict.</summary>
    public Shift? OpenAfterConflict { get; set; }

    public SaveShiftResult SaveResult { get; set; } = SaveShiftResult.Saved;

    public int Saves { get; private set; }

    public List<CancellationToken> WriteTokens { get; } = new();

    public Task<Shift?> FindOpenAsync(Guid employeeId, CancellationToken cancellationToken) =>
        Task.FromResult(OpenSequence.Count > 0 ? OpenSequence.Dequeue() : Open);

    public Task<Shift?> FindAsync(Guid shiftId, CancellationToken cancellationToken) =>
        Task.FromResult(Added.Concat(new[] { Open, Latest }.OfType<Shift>()).FirstOrDefault(s => s.Id == shiftId));

    public Task<Shift?> FindLatestAsync(Guid employeeId, CancellationToken cancellationToken) => Task.FromResult(Latest);

    public Task<AddShiftResult> AddOpenShiftAsync(Shift shift, CancellationToken cancellationToken)
    {
        WriteTokens.Add(cancellationToken);
        if (AddResult == AddShiftResult.Added)
        {
            Added.Add(shift);
        }
        else
        {
            Open = OpenAfterConflict;
        }

        return Task.FromResult(AddResult);
    }

    public Task<SaveShiftResult> SaveClosedShiftAsync(Shift shift, CancellationToken cancellationToken)
    {
        WriteTokens.Add(cancellationToken);
        Saves++;
        return Task.FromResult(SaveResult);
    }

    public Task<IReadOnlyList<Shift>> ListAsync(
        Guid? employeeId, DateTimeOffset from, DateTimeOffset to, bool includeOpenFromEarlier, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Shift>>(Added);
}

internal static class EntityIds
{
    /// <summary>Assigns an id like persistence would (ids are set by EF Core on insert).</summary>
    public static T WithId<T>(this T entity, Guid? id = null) where T : class
    {
        typeof(T).GetProperty("Id")!.SetValue(entity, id ?? Guid.NewGuid());
        return entity;
    }
}
