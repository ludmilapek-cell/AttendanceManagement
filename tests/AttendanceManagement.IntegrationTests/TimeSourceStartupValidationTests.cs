using AttendanceManagement.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Options;

namespace AttendanceManagement.IntegrationTests;

public class TimeSourceStartupValidationTests
{
    [Fact]
    public void Api_refuses_to_start_with_an_unsafe_time_provider_configuration()
    {
        using var factory = new ApiFactory().WithWebHostBuilder(builder =>
            builder.UseSetting("TimeProvider:BaseUrl", "http://insecure.example/"));

        var ex = Assert.Throws<OptionsValidationException>(() => factory.CreateClient());

        Assert.Contains(ex.Failures, f => f.Contains("BaseUrl", StringComparison.Ordinal));
    }
}
