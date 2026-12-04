using AttendanceManagement.Domain.Tenancy;

namespace AttendanceManagement.UnitTests.Domain;

public class TenantTests
{
    [Fact]
    public void Create_uses_Zurich_time_zone_and_starts_active()
    {
        var tenant = Tenant.Create("  Muster AG ");

        Assert.Equal("Muster AG", tenant.Name);
        Assert.Equal("Europe/Zurich", tenant.TimeZoneId);
        Assert.True(tenant.IsActive);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void Name_is_required(string name)
    {
        Assert.Throws<ArgumentException>(() => Tenant.Create(name));
    }
}
