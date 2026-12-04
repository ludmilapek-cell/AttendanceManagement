namespace AttendanceManagement.Infrastructure.Time;

/// <summary>
/// Settings for the external Europe/Zurich time API, bound from the "TimeProvider" configuration section
/// and validated at startup (<see cref="ExternalTimeProviderOptionsValidator"/>).
/// </summary>
public sealed class ExternalTimeProviderOptions
{
    public const string SectionName = "TimeProvider";

    /// <summary>HTTPS base address of the provider, for example https://timeapi.io/.</summary>
    public Uri? BaseUrl { get; set; }

    /// <summary>Stored with every punch as its time source (ClockInSource / ClockOutSource).</summary>
    public string ProviderName { get; set; } = "timeapi.io";

    public ExternalTimeResilienceOptions Resilience { get; set; } = new();
}

/// <summary>Approved resilience policy (CLAUDE.md): 2 s per attempt, up to 2 retries, 8 s in total, circuit breaker.</summary>
public sealed class ExternalTimeResilienceOptions
{
    /// <summary>Timeout of a single HTTP attempt.</summary>
    public TimeSpan AttemptTimeout { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>Additional attempts after the first one, for transient failures only. 0 disables retries.</summary>
    public int MaxRetryAttempts { get; set; } = 2;

    /// <summary>Base delay of the exponential backoff (jitter is always applied).</summary>
    public TimeSpan BaseDelay { get; set; } = TimeSpan.FromMilliseconds(200);

    /// <summary>Upper bound for the whole call, across all attempts and delays.</summary>
    public TimeSpan TotalTimeout { get; set; } = TimeSpan.FromSeconds(8);

    public ExternalTimeCircuitBreakerOptions CircuitBreaker { get; set; } = new();
}

public sealed class ExternalTimeCircuitBreakerOptions
{
    /// <summary>Share of failed attempts within <see cref="SamplingDuration"/> that opens the circuit.</summary>
    public double FailureRatio { get; set; } = 0.5;

    /// <summary>Minimum number of attempts in the sampling window before the circuit can open.</summary>
    public int MinimumThroughput { get; set; } = 4;

    public TimeSpan SamplingDuration { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>How long the circuit stays open (calls fail fast) before a trial call is let through.</summary>
    public TimeSpan BreakDuration { get; set; } = TimeSpan.FromSeconds(15);
}
