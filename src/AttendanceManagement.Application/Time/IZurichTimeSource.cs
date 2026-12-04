using AttendanceManagement.Domain.Time;

namespace AttendanceManagement.Application.Time;

/// <summary>
/// The only source of punch times: the current time in Europe/Zurich from an external time API.
/// There is deliberately no fallback (no system clock, no cache, no queue); see CLAUDE.md.
/// </summary>
public interface IZurichTimeSource
{
    /// <summary>Gets the current Europe/Zurich time from the external provider.</summary>
    /// <exception cref="TimeSourceUnavailableException">
    /// The provider could not be reached in time (timeouts, exhausted retries, open circuit, non-success status).
    /// </exception>
    /// <exception cref="TimeSourceInvalidResponseException">The provider answered with an unusable timestamp.</exception>
    /// <exception cref="OperationCanceledException">The caller cancelled the request.</exception>
    Task<ZurichTimestamp> GetCurrentAsync(CancellationToken cancellationToken);
}
