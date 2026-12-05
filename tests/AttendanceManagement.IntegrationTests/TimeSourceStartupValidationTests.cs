using AttendanceManagement.Application.Time;
using AttendanceManagement.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace AttendanceManagement.IntegrationTests;

public class TimeSourceStartupValidationTests
{
    [Theory]
    [InlineData("TimeProvider:Primary:BaseUrl", "http://insecure.example/", "Primary:BaseUrl")]
    [InlineData("TimeProvider:Secondary:BaseUrl", "http://insecure.example/", "Secondary:BaseUrl")]
    [InlineData("TimeProvider:Secondary:ProviderName", "timeapi.io", "Secondary:ProviderName must differ")]
    [InlineData("TimeProvider:TotalTimeout", "00:00:05", "must add up to at most TimeProvider:TotalTimeout")]
    public void Api_refuses_to_start_with_an_unsafe_time_provider_configuration(string key, string value, string expected)
    {
        using var factory = new ApiFactory().WithWebHostBuilder(builder => builder.UseSetting(key, value));

        var ex = Assert.Throws<OptionsValidationException>(() => factory.CreateClient());

        Assert.Contains(ex.Failures, f => f.Contains(expected, StringComparison.Ordinal));
    }

    [Fact]
    public void The_configured_time_source_is_the_failover_over_both_providers()
    {
        using var factory = new ApiFactory();
        using var scope = factory.Services.CreateScope();

        var source = scope.ServiceProvider.GetRequiredService<IZurichTimeSource>();

        Assert.Equal("FailoverZurichTimeSource", source.GetType().Name);
    }
}
