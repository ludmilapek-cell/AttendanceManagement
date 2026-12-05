using Microsoft.Extensions.Logging;

namespace AttendanceManagement.Api.Infrastructure;

/// <summary>API diagnostics. Only opaque ids, never names, emails, passwords, cookies or tokens.</summary>
internal static partial class ApiLog
{
    [LoggerMessage(EventId = 2001, Level = LogLevel.Warning, Message = "Sign-in refused for user {UserId}: account locked out")]
    public static partial void SignInLockedOut(ILogger logger, Guid userId);

    [LoggerMessage(EventId = 2002, Level = LogLevel.Warning, Message = "Sign-in refused for user {UserId}: tenant or employee inactive")]
    public static partial void SignInInactive(ILogger logger, Guid userId);

    [LoggerMessage(EventId = 2003, Level = LogLevel.Information, Message = "User {UserId} signed in")]
    public static partial void SignedIn(ILogger logger, Guid userId);

    [LoggerMessage(EventId = 2101, Level = LogLevel.Warning,
        Message = "Clock-out for shift {ShiftId} rejected: provider time is earlier than the clock-in. Nothing was written")]
    public static partial void ClockOutBeforeClockIn(ILogger logger, Guid shiftId);

    [LoggerMessage(EventId = 2102, Level = LogLevel.Warning,
        Message = "Clock-in rejected: provider time is earlier than the clock-out of shift {ShiftId}. Nothing was written")]
    public static partial void ClockInBeforePreviousClockOut(ILogger logger, Guid shiftId);
}
