using AttendanceManagement.Infrastructure.Time;

namespace AttendanceManagement.UnitTests.Infrastructure.Time;

public class ExternalTimeProviderOptionsValidatorTests
{
    private static ExternalTimeProviderOptions Valid() => new();

    private static void AssertFails(ExternalTimeProviderOptions options, string expectedFragment)
    {
        var result = new ExternalTimeProviderOptionsValidator().Validate(null, options);

        Assert.True(result.Failed);
        Assert.Contains(result.Failures!, f => f.Contains(expectedFragment, StringComparison.Ordinal));
    }

    [Fact]
    public void Defaults_match_the_approved_policy_and_are_valid()
    {
        var options = Valid();

        Assert.True(new ExternalTimeProviderOptionsValidator().Validate(null, options).Succeeded);
        Assert.Equal(TimeSpan.FromSeconds(8), options.TotalTimeout);

        Assert.Equal("timeapi.io", options.Primary.ProviderName);
        Assert.Equal(TimeSpan.FromSeconds(2), options.Primary.Resilience.AttemptTimeout);
        Assert.Equal(1, options.Primary.Resilience.MaxRetryAttempts);
        Assert.Equal(TimeSpan.FromSeconds(4.5), options.Primary.Resilience.TotalTimeout);

        Assert.True(options.Secondary.Enabled);
        Assert.Equal("time.now", options.Secondary.ProviderName);
        Assert.Equal(TimeSpan.FromSeconds(1.5), options.Secondary.Resilience.AttemptTimeout);
        Assert.Equal(1, options.Secondary.Resilience.MaxRetryAttempts);
        Assert.Equal(TimeSpan.FromSeconds(3.5), options.Secondary.Resilience.TotalTimeout);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("http://timeapi.io/")]
    [InlineData("/relative")]
    public void Base_urls_must_be_absolute_https(string? url)
    {
        var primary = Valid();
        primary.Primary.BaseUrl = url is null ? null : new Uri(url, UriKind.RelativeOrAbsolute);
        var secondary = Valid();
        secondary.Secondary.BaseUrl = url is null ? null : new Uri(url, UriKind.RelativeOrAbsolute);

        AssertFails(primary, "Primary:BaseUrl");
        AssertFails(secondary, "Secondary:BaseUrl");
    }

    [Fact]
    public void Provider_name_is_required()
    {
        var options = Valid();
        options.Primary.ProviderName = " ";

        AssertFails(options, "Primary:ProviderName");
    }

    [Fact]
    public void Provider_names_must_differ_so_each_punch_shows_its_source()
    {
        var options = Valid();
        options.Secondary.ProviderName = "TimeApi.io";

        AssertFails(options, "Secondary:ProviderName must differ");
    }

    [Fact]
    public void The_providers_budgets_must_fit_in_the_overall_total()
    {
        var options = Valid();
        options.Secondary.Resilience.TotalTimeout = TimeSpan.FromSeconds(4); // 4.5 + 4 > 8

        AssertFails(options, "must add up to at most TimeProvider:TotalTimeout");
    }

    [Fact]
    public void A_disabled_secondary_is_neither_validated_nor_counted_in_the_budget()
    {
        var options = Valid();
        options.Secondary.Enabled = false;
        options.Secondary.BaseUrl = null;
        options.Primary.Resilience.TotalTimeout = TimeSpan.FromSeconds(8);
        options.Primary.Resilience.MaxRetryAttempts = 2;

        Assert.True(new ExternalTimeProviderOptionsValidator().Validate(null, options).Succeeded);
    }

    [Fact]
    public void Provider_budget_must_cover_one_attempt()
    {
        var options = Valid();
        options.Primary.Resilience.TotalTimeout = TimeSpan.FromSeconds(1);

        AssertFails(options, "Primary:Resilience:TotalTimeout");
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(6)]
    public void Retry_count_is_bounded(int retries)
    {
        var options = Valid();
        options.Secondary.Resilience.MaxRetryAttempts = retries;

        AssertFails(options, "Secondary:Resilience:MaxRetryAttempts");
    }

    [Fact]
    public void Sampling_duration_must_be_at_least_twice_the_attempt_timeout()
    {
        var options = Valid();
        options.Primary.Resilience.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(3);

        AssertFails(options, "SamplingDuration");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1.5)]
    public void Failure_ratio_must_be_in_range(double ratio)
    {
        var options = Valid();
        options.Primary.Resilience.CircuitBreaker.FailureRatio = ratio;

        AssertFails(options, "FailureRatio");
    }

    [Fact]
    public void Minimum_throughput_and_break_duration_respect_polly_minimums()
    {
        var options = Valid();
        options.Secondary.Resilience.CircuitBreaker.MinimumThroughput = 1;
        options.Secondary.Resilience.CircuitBreaker.BreakDuration = TimeSpan.FromMilliseconds(100);

        AssertFails(options, "MinimumThroughput");
        AssertFails(options, "BreakDuration");
    }
}
