using AttendanceManagement.Infrastructure.Time;

var builder = WebApplication.CreateBuilder(args);

// Punch times come only from the external Europe/Zurich time API (validated at startup).
builder.Services.AddExternalZurichTimeSource(builder.Configuration);

var app = builder.Build();

app.Run();
