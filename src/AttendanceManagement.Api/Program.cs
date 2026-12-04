using AttendanceManagement.Infrastructure.Persistence;
using AttendanceManagement.Infrastructure.Time;

var builder = WebApplication.CreateBuilder(args);

// Punch times come only from the external Europe/Zurich time API (validated at startup).
builder.Services.AddExternalZurichTimeSource(builder.Configuration);
builder.Services.AddPersistence(builder.Configuration);

var app = builder.Build();

// Local development only (Database:MigrateOnStartup / Database:SeedDemoData); off by default.
await app.Services.InitializeDatabaseAsync();

app.Run();
