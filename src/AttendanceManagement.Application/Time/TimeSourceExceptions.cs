namespace AttendanceManagement.Application.Time;

/// <summary>A valid external timestamp could not be obtained. The punch must not be recorded (HTTP 503).</summary>
public abstract class TimeSourceException : Exception
{
    protected TimeSourceException(string message, Exception? innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>The time provider could not be reached or did not answer successfully in time.</summary>
public sealed class TimeSourceUnavailableException : TimeSourceException
{
    public TimeSourceUnavailableException(string message, TimeSpan? retryAfter = null, Exception? innerException = null)
        : base(message, innerException)
    {
        RetryAfter = retryAfter;
    }

    /// <summary>When known (for example while the circuit breaker is open), how long before trying again.</summary>
    public TimeSpan? RetryAfter { get; }
}

/// <summary>The time provider answered, but the payload is not a valid, unambiguous Europe/Zurich timestamp.</summary>
public sealed class TimeSourceInvalidResponseException : TimeSourceException
{
    public TimeSourceInvalidResponseException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}
