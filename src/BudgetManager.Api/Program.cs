var builder = WebApplication.CreateBuilder(args);

builder.Services.AddHealthChecks();

var app = builder.Build();

// HTTPS is terminated by the reverse proxy (Caddy) in front of the API, so no redirection here.
app.MapHealthChecks("/health");

app.Run();
