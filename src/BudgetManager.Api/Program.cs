using BudgetManager.Api;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;

var builder = WebApplication.CreateBuilder(args);

// Development reads it from appsettings.Development.json (the local Docker database).
// Production gets it from the environment (ConnectionStrings__Budget), never from a committed file.
var connectionString = builder.Configuration.GetConnectionString("Budget");
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException("The 'Budget' connection string is not configured.");
}

builder.Services.AddBudgetDatabase(connectionString);
builder.Services.AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>("database", tags: ["ready"], timeout: TimeSpan.FromSeconds(3));

var app = builder.Build();

// HTTPS is terminated by the reverse proxy (Caddy) in front of the API, so no redirection here.

// Liveness: public and cheap. Says the API process is up; never touches the database.
app.MapHealthChecks("/health", new HealthCheckOptions { Predicate = _ => false });

// Readiness: checks the database. For the deployment's internal checks; not exposed through Caddy.
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") });

app.Run();
