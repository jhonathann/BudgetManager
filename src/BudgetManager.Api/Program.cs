using BudgetManager.Api.Auth;
using BudgetManager.Api.Budgeting;
using BudgetManager.Api.Categories;
using BudgetManager.Api.Hosting;
using BudgetManager.Api.Movements;
using BudgetManager.Api.Wealth;
using BudgetManager.Infrastructure;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseBodyLimit();

// Fails fast if the connection string or the pairing code key is missing (see ServiceRegistration).
builder.Services.AddBudgetInfrastructure(builder.Configuration);
builder.Services.AddBudgetAuthentication(builder.Configuration);
builder.Services.AddBudgetRateLimiting();
builder.Services.AddBudgetForwardedHeaders(builder.Configuration, builder.Environment);
builder.Services.ConfigureHttpJsonOptions(options => BudgetManager.Contracts.ContractJson.Configure(options.SerializerOptions));
builder.Services.AddSingleton<BudgetManager.Api.Auth.AdminAudit>();
builder.Services.AddSingleton<BudgetManager.Api.Budgeting.IncomeAudit>();
builder.Services.AddSingleton<BudgetManager.Api.Movements.MovementAudit>();
builder.Services.AddSingleton<BudgetManager.Api.Wealth.AccountEntryAudit>();
builder.Services.AddSingleton<BudgetManager.Api.Wealth.SplitAudit>();
builder.Services.AddHostedService<BudgetManager.Api.Auth.IdleDeviceSweep>();
builder.Services.AddProblemDetails();
builder.Services.AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>("database", tags: ["ready"], timeout: TimeSpan.FromSeconds(3));

var app = builder.Build();

// Errors without a body (a request body that can't be read: unknown enum, broken JSON; 401, 403, 429) get a
// problem document, like every other error (AddProblemDetails above). No exception details outside Development.
app.UseStatusCodePages();
app.UseNoStoreForApi();
app.UseSecurityHeaders();
app.UseErrorResponses(app.Environment); // after the headers above, so error responses keep them
app.UseBodyLimit();

// HTTPS is terminated by the reverse proxy (Caddy) in front of the API, so no redirection here.
// The client's real address, from Caddy's header, before anything keys on it (rate limits).
app.UseForwardedHeaders();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

// Liveness: public and cheap. Says the API process is up; never touches the database.
app.MapHealthChecks("/health", new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();

// Readiness: checks the database. For the deployment's internal checks; not exposed through Caddy.
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") }).AllowAnonymous();

// The API lives under /api; every other path will belong to the web app (D28). Every endpoint requires a
// signed-in device unless it calls AllowAnonymous() (D15).
var api = app.MapGroup("/api");
api.MapPairingEndpoints();
api.MapSessionEndpoints();
api.MapMemberEndpoints();
api.MapCategoryEndpoints();
api.MapIncomeEndpoints();
api.MapAllocationEndpoints();
api.MapOverviewEndpoints();
api.MapSummaryEndpoints();
api.MapMovementEndpoints();
api.MapWealthEndpoints();
api.MapAccountEntryEndpoints();
api.MapSplitEndpoints();
api.MapApiNotFound();

app.MapWebApp();

app.Run();
