using AttendanceManagement.Infrastructure.Time;

namespace AttendanceManagement.UnitTests.Infrastructure.Time;

public class ExternalTimeProviderOptionsValidatorTests
{
    private static ExternalTimeProviderOptions Valid() => new() { BaseUrl = new Uri("https://timeapi.io/") };

    private static void AssertFails(ExternalTimeProviderOptions options, string expectedFragment)
    {
        var result = new ExternalTimeProviderOptionsValidator().Validate(null, options);

        Assert.True(result.Failed);
        Assert.Contains(result.Failures!, f => f.Contains(expectedFragment, StringComparison.Ordinal));
    }

    [Fact]
    public void Defaults_with_a_base_url_match_the_approved_policy_and_are_valid()
    {
        var options = Valid();

        Assert.True(new ExternalTimeProviderOptionsValidator().Validate(null, options).Succeeded);
        Assert.Equal(TimeSpan.FromSeconds(2), options.Resilience.AttemptTimeout);
        Assert.Equal(2, options.Resilience.MaxRetryAttempts);
        Assert.Equal(TimeSpan.FromSeconds(8), options.Resilience.TotalTimeout);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("http://timeapi.io/")]
    [InlineData("/relative")]
    public void Base_url_must_be_absolute_https(string? url)
    {
        var options = Valid();
        options.BaseUrl = url is null ? null : new Uri(url, UriKind.RelativeOrAbsolute);

        AssertFails(options, "BaseUrl");
    }

    [Fact]
    public void Provider_name_is_required()
    {
        var options = Valid();
        options.ProviderName = " ";

        AssertFails(options, "ProviderName");
    }

    [Fact]
    public void Total_timeout_must_cover_one_attempt()
    {
        var options = Valid();
        options.Resilience.TotalTimeout = TimeSpan.FromSeconds(1);

        AssertFails(options, "TotalTimeout");
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(6)]
    public void Retry_count_is_bounded(int retries)
    {
        var options = Valid();
        options.Resilience.MaxRetryAttempts = retries;

        AssertFails(options, "MaxRetryAttempts");
    }

    [Fact]
    public void Sampling_duration_must_be_at_least_twice_the_attempt_timeout()
    {
        var options = Valid();
        options.Resilience.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(3);

        AssertFails(options, "SamplingDuration");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1.5)]
    public void Failure_ratio_must_be_in_range(double ratio)
    {
        var options = Valid();
        options.Resilience.CircuitBreaker.FailureRatio = ratio;

        AssertFails(options, "FailureRatio");
    }

    [Fact]
    public void Minimum_throughput_and_break_duration_respect_polly_minimums()
    {
        var options = Valid();
        options.Resilience.CircuitBreaker.MinimumThroughput = 1;
        options.Resilience.CircuitBreaker.BreakDuration = TimeSpan.FromMilliseconds(100);

        AssertFails(options, "MinimumThroughput");
        AssertFails(options, "BreakDuration");
    }
}
