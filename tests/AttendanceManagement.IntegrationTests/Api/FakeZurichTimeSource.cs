using AttendanceManagement.Application.Time;
using AttendanceManagement.Domain.Time;

namespace AttendanceManagement.IntegrationTests.Api;

/// <summary>
/// Stands in for the external time API. By default every call returns the next minute after
/// 2026-12-04 08:00 (+01:00). Tests can queue a specific value or make it fail.
/// </summary>
public sealed class FakeZurichTimeSource : IZurichTimeSource
{
    public static readonly DateTimeOffset Base = new(2026, 12, 4, 8, 0, 0, TimeSpan.FromHours(1));

    private long _minutes;
    private int _calls;
    private Func<Task>? _during;

    public int Calls => Volatile.Read(ref _calls);

    public DateTimeOffset? NextValue { get; set; }

    public Exception? Failure { get; set; }

    /// <summary>Runs (once) while the "time call" is in flight, to make a concurrent change at that moment.</summary>
    public Func<Task>? During
    {
        get => Volatile.Read(ref _during);
        set => Volatile.Write(ref _during, value);
    }

    public void Reset()
    {
        NextValue = null;
        Failure = null;
        During = null;
        Interlocked.Exchange(ref _calls, 0);
    }

    public async Task<ZurichTimestamp> GetCurrentAsync(CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _calls);
        if (Interlocked.Exchange(ref _during, null) is { } during)
        {
            await during();
        }

        if (Failure is not null)
        {
            throw Failure;
        }

        var value = NextValue ?? Base.AddMinutes(Interlocked.Increment(ref _minutes));
        NextValue = null;
        return ZurichTimestamp.Create(value, "fake-time-api");
    }
}
