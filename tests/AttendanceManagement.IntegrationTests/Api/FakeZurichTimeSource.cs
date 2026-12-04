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

    public int Calls => Volatile.Read(ref _calls);

    public DateTimeOffset? NextValue { get; set; }

    public Exception? Failure { get; set; }

    public void Reset()
    {
        NextValue = null;
        Failure = null;
        Interlocked.Exchange(ref _calls, 0);
    }

    public Task<ZurichTimestamp> GetCurrentAsync(CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _calls);
        if (Failure is not null)
        {
            return Task.FromException<ZurichTimestamp>(Failure);
        }

        var value = NextValue ?? Base.AddMinutes(Interlocked.Increment(ref _minutes));
        NextValue = null;
        return Task.FromResult(ZurichTimestamp.Create(value, "fake-time-api"));
    }
}
