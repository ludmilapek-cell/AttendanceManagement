using AttendanceManagement.Domain.Time;

namespace AttendanceManagement.Domain.Tenancy;

/// <summary>A customer company. Every tenant-owned record carries its <see cref="Id"/>.</summary>
public sealed class Tenant
{
    public const int NameMaxLength = 200;
    public const int TimeZoneIdMaxLength = 64;

    private Tenant()
    {
        Name = string.Empty;
        TimeZoneId = ZurichTimeZone.Id;
    }

    /// <summary>Assigned by persistence when the tenant is first saved.</summary>
    public Guid Id { get; private set; }

    public string Name { get; private set; }

    /// <summary>Recording time zone. Only Europe/Zurich is supported (analysis A4).</summary>
    public string TimeZoneId { get; private set; }

    public bool IsActive { get; private set; }

    public static Tenant Create(string name) => new()
    {
        Name = Guard.RequiredText(name, NameMaxLength, nameof(name)),
        TimeZoneId = ZurichTimeZone.Id,
        IsActive = true,
    };

    public void Deactivate() => IsActive = false;

    public void Activate() => IsActive = true;
}
