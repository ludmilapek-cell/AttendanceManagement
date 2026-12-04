using AttendanceManagement.Domain.Time;
using Microsoft.Extensions.Options;

namespace AttendanceManagement.Infrastructure.Time;

/// <summary>
/// Fails startup on an unsafe or inconsistent time-provider configuration, instead of failing on the first punch.
/// Limits also respect Polly's own minimums (timeouts of at least 10 ms, break duration of at least 0.5 s).
/// </summary>
internal sealed class ExternalTimeProviderOptionsValidator : IValidateOptions<ExternalTimeProviderOptions>
{
    private static readonly TimeSpan MinTimeout = TimeSpan.FromMilliseconds(10);
    private static readonly TimeSpan MaxAttemptTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan MaxTotalTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan MaxBaseDelay = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan MinBreakDuration = TimeSpan.FromMilliseconds(500);
    private const int MaxRetries = 5;

    public ValidateOptionsResult Validate(string? name, ExternalTimeProviderOptions options)
    {
        var failures = new List<string>();
        var prefix = ExternalTimeProviderOptions.SectionName;

        if (options.BaseUrl is null || !options.BaseUrl.IsAbsoluteUri || options.BaseUrl.Scheme != Uri.UriSchemeHttps)
        {
            failures.Add($"{prefix}:BaseUrl must be an absolute https:// URL.");
        }

        if (string.IsNullOrWhiteSpace(options.ProviderName) || options.ProviderName.Length > ZurichTimestamp.SourceMaxLength)
        {
            failures.Add($"{prefix}:ProviderName is required and must be at most {ZurichTimestamp.SourceMaxLength} characters.");
        }

        var r = options.Resilience;
        if (r is null)
        {
            failures.Add($"{prefix}:Resilience is required.");
            return ValidateOptionsResult.Fail(failures);
        }

        if (r.AttemptTimeout < MinTimeout || r.AttemptTimeout > MaxAttemptTimeout)
        {
            failures.Add($"{prefix}:Resilience:AttemptTimeout must be between {MinTimeout} and {MaxAttemptTimeout}.");
        }

        if (r.MaxRetryAttempts is < 0 or > MaxRetries)
        {
            failures.Add($"{prefix}:Resilience:MaxRetryAttempts must be between 0 and {MaxRetries}.");
        }

        if (r.BaseDelay < TimeSpan.Zero || r.BaseDelay > MaxBaseDelay)
        {
            failures.Add($"{prefix}:Resilience:BaseDelay must be between 0 and {MaxBaseDelay}.");
        }

        if (r.TotalTimeout < r.AttemptTimeout || r.TotalTimeout > MaxTotalTimeout)
        {
            failures.Add($"{prefix}:Resilience:TotalTimeout must be at least AttemptTimeout and at most {MaxTotalTimeout}.");
        }

        var cb = r.CircuitBreaker;
        if (cb is null)
        {
            failures.Add($"{prefix}:Resilience:CircuitBreaker is required.");
        }
        else
        {
            if (cb.FailureRatio is <= 0 or > 1)
            {
                failures.Add($"{prefix}:Resilience:CircuitBreaker:FailureRatio must be greater than 0 and at most 1.");
            }

            if (cb.MinimumThroughput < 2)
            {
                failures.Add($"{prefix}:Resilience:CircuitBreaker:MinimumThroughput must be at least 2.");
            }

            if (cb.SamplingDuration < r.AttemptTimeout * 2)
            {
                failures.Add($"{prefix}:Resilience:CircuitBreaker:SamplingDuration must be at least twice AttemptTimeout.");
            }

            if (cb.BreakDuration < MinBreakDuration)
            {
                failures.Add($"{prefix}:Resilience:CircuitBreaker:BreakDuration must be at least {MinBreakDuration}.");
            }
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
