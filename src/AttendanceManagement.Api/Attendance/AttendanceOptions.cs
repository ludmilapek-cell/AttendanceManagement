namespace AttendanceManagement.Api.Attendance;

/// <summary>Bound from the "Attendance" section.</summary>
public sealed class AttendanceOptions
{
    public const string SectionName = "Attendance";

    /// <summary>An open shift older than this is flagged as possibly forgotten (display only; design D11).</summary>
    public double OverdueAfterHours { get; set; } = 16;
}
