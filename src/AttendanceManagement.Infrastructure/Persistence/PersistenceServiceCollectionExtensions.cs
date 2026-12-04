using AttendanceManagement.Application.Attendance;
using AttendanceManagement.Infrastructure.Accounts;
using AttendanceManagement.Infrastructure.Employees;
using AttendanceManagement.Application.Employees;
using AttendanceManagement.Application.Tenancy;
using AttendanceManagement.Infrastructure.Persistence.Identity;
using AttendanceManagement.Infrastructure.Persistence.Repositories;
using AttendanceManagement.Infrastructure.Tenancy;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AttendanceManagement.Infrastructure.Persistence;

public static class PersistenceServiceCollectionExtensions
{
    public const string ConnectionStringName = "Attendance";

    /// <summary>Registers the tenant context, the DbContext (SQL Server), Identity stores and repositories.</summary>
    public static IServiceCollection AddPersistence(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<DatabaseOptions>(configuration.GetSection(DatabaseOptions.SectionName));

        services.AddScoped<TenantContext>();
        services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());
        services.AddScoped<TenantWriteGuardInterceptor>();

        services.AddDbContext<AttendanceDbContext>((sp, options) =>
        {
            // Read lazily so test hosts can override the connection string.
            var connectionString = sp.GetRequiredService<IConfiguration>().GetConnectionString(ConnectionStringName)
                ?? throw new InvalidOperationException($"ConnectionStrings:{ConnectionStringName} is not configured.");
            options.UseSqlServer(connectionString);
            options.AddInterceptors(sp.GetRequiredService<TenantWriteGuardInterceptor>());
        });

        services.AddIdentityCore<ApplicationUser>(options =>
            {
                options.User.RequireUniqueEmail = true;
                options.Password.RequiredLength = 10;
                options.Lockout.AllowedForNewUsers = true;
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
            })
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<AttendanceDbContext>()
            .AddClaimsPrincipalFactory<AppClaimsPrincipalFactory>();

        services.AddScoped<IShiftRepository, ShiftRepository>();
        services.AddScoped<IEmployeeRepository, EmployeeRepository>();
        services.AddScoped<IEmployeeDirectory, EmployeeDirectory>();
        services.AddScoped<IEmployeeAccounts, EmployeeAccounts>();
        services.AddScoped<AccountReader>();

        return services;
    }
}
