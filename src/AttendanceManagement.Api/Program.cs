using AttendanceManagement.Api.Attendance;
using AttendanceManagement.Api.Auth;
using AttendanceManagement.Api.Errors;
using AttendanceManagement.Api.Infrastructure;
using AttendanceManagement.Application.Attendance;
using AttendanceManagement.Application.Employees;
using AttendanceManagement.Infrastructure.Persistence;
using AttendanceManagement.Infrastructure.Time;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;

var builder = WebApplication.CreateBuilder(args);

// Errors: RFC 9457 ProblemDetails; a failed time lookup becomes 503 (nothing recorded).
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<TimeSourceExceptionHandler>();

// Punch times come only from the external Europe/Zurich time API (validated at startup).
builder.Services.AddExternalZurichTimeSource(builder.Configuration);
builder.Services.AddPersistence(builder.Configuration);
builder.Services.AddApiAuthentication(builder.Configuration, builder.Environment);
builder.Services.AddApiRateLimiting(builder.Configuration);

// Display-only "now" (isOverdue, design D11). Never used for a punch; Domain/Application/Infrastructure can't use it.
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.Configure<AttendanceOptions>(builder.Configuration.GetSection(AttendanceOptions.SectionName));
builder.Services.AddSingleton<ShiftMapper>();

// Controllers (design D16). Binding errors use the same ProblemDetails contract as the rest of the API.
builder.Services.AddControllers().ConfigureApiBehaviorOptions(options =>
    options.InvalidModelStateResponseFactory = ApiProblems.InvalidModelState);

builder.Services.AddScoped<AttendanceService>();
builder.Services.AddScoped<EmployeeAdminService>();

// Readiness covers the database only: a time-provider outage must not take healthy instances out of rotation.
builder.Services.AddHealthChecks().AddDbContextCheck<AttendanceDbContext>("database", tags: ["ready"]);

var app = builder.Build();

// Local development only (Database:MigrateOnStartup / Database:SeedDemoData); off by default.
await app.Services.InitializeDatabaseAsync();

app.UseExceptionHandler();
app.UseStatusCodePages();
if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}

app.UseMiddleware<SecurityHeadersMiddleware>();

// The built SPA (web/ -> wwwroot) is public; its API calls are authorized as usual.
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseMiddleware<CsrfHeaderMiddleware>();
app.UseAuthentication();
app.UseMiddleware<TenantContextMiddleware>();
app.UseAuthorization();
app.UseRateLimiter();

app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = r => r.Tags.Contains("ready") }).AllowAnonymous();
app.MapControllers();

// Client-side routes such as /admin/employees get the SPA. /api and /health are excluded so that unknown API
// routes still answer 401/404 instead of HTML.
app.MapFallbackToFile("{*path:nonfile:regex(^(?!(api|health)(/|$)).*$)}", "index.html").AllowAnonymous();

app.Run();
