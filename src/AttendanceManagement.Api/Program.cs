var builder = WebApplication.CreateBuilder(args);

// Service registration (Infrastructure, auth, endpoints) is added in the following delivery steps.

var app = builder.Build();

app.Run();
