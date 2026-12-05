namespace AttendanceManagement.Infrastructure.Time;

/// <summary>
/// Settings for the external Europe/Zurich time providers, bound from the "TimeProvider" configuration section and
/// validated at startup (<see cref="ExternalTimeProviderOptionsValidator"/>). The primary (timeapi.io) is always
/// asked first; the secondary (time.now) only when the primary gave no valid time. Plan: 2026-12-05.
/// </summary>
public sealed class ExternalTimeProviderOptions
{
    public const string SectionName = "TimeProvider";

    /// <summary>Approved upper bound for a whole lookup, across both providers. Each provider's budget must fit in it.</summary>
    public TimeSpan TotalTimeout { get; set; } = TimeSpan.FromSeconds(8);

    public ExternalTimeEndpointOptions Primary { get; set; } = new()
    {
        BaseUrl = new Uri("https://timeapi.io/"),
        ProviderName = "timeapi.io",
        Resilience = new ExternalTimeResilienceOptions
        {
            AttemptTimeout = TimeSpan.FromSeconds(2),
            MaxRetryAttempts = 1,
            TotalTimeout = TimeSpan.FromSeconds(4.5),
        },
    };

    public SecondaryTimeEndpointOptions Secondary { get; set; } = new()
    {
        BaseUrl = new Uri("https://time.now/"),
        ProviderName = "time.now",
        Resilience = new ExternalTimeResilienceOptions
        {
            AttemptTimeout = TimeSpan.FromSeconds(1.5),
            MaxRetryAttempts = 1,
            TotalTimeout = TimeSpan.FromSeconds(3.5),
        },
    };
}

/// <summary>One external provider: where it is, the name stored with each punch it stamps, and its resilience policy.</summary>
public class ExternalTimeEndpointOptions
{
    /// <summary>HTTPS base address of the provider, for example https://timeapi.io/.</summary>
    public Uri? BaseUrl { get; set; }

    /// <summary>Stored with every punch this provider stamps (ClockInSource / ClockOutSource).</summary>
    public string ProviderName { get; set; } = string.Empty;

    public ExternalTimeResilienceOptions Resilience { get; set; } = new();
}

public sealed class SecondaryTimeEndpointOptions : ExternalTimeEndpointOptions
{
    /// <summary>When false, only the primary is used (the original single-provider policy).</summary>
    public bool Enabled { get; set; } = true;
}

/// <summary>Per-provider resilience policy: per-attempt timeout, retries with exponential backoff and jitter, budget, circuit breaker.</summary>
public sealed class ExternalTimeResilienceOptions
{
    /// <summary>Timeout of a single HTTP attempt.</summary>
    public TimeSpan AttemptTimeout { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>Additional attempts after the first one, for transient failures only. 0 disables retries.</summary>
    public int MaxRetryAttempts { get; set; } = 1;

    /// <summary>Base delay of the exponential backoff (jitter is always applied).</summary>
    public TimeSpan BaseDelay { get; set; } = TimeSpan.FromMilliseconds(200);

    /// <summary>This provider's budget: upper bound for its attempts and delays together.</summary>
    public TimeSpan TotalTimeout { get; set; } = TimeSpan.FromSeconds(4);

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
