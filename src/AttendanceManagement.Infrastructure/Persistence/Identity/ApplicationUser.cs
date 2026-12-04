using Microsoft.AspNetCore.Identity;

namespace AttendanceManagement.Infrastructure.Persistence.Identity;

/// <summary>A login identity. Each user belongs to exactly one tenant (analysis A3); email is globally unique.</summary>
public sealed class ApplicationUser : IdentityUser<Guid>
{
    public Guid TenantId { get; set; }
}
