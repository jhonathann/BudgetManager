using BudgetManager.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

// Development reads it from appsettings.Development.json (the local Docker database).
// Production gets it from the environment (ConnectionStrings__Budget), never from a committed file.
var connectionString = builder.Configuration.GetConnectionString("Budget");
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException("The 'Budget' connection string is not configured.");
}

builder.Services.AddBudgetDatabase(connectionString);
builder.Services.AddHealthChecks().AddDbContextCheck<BudgetDbContext>();

var app = builder.Build();

// HTTPS is terminated by the reverse proxy (Caddy) in front of the API, so no redirection here.
// /health returns 200 only when the API can reach the database.
app.MapHealthChecks("/health");

app.Run();
