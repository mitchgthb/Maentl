using BL.Effort;
using BL.Interfaces;
using BL.Observers;
using BL.Services;
using Maentl.Auth;
using Maentl.Data;
using Maentl.Hubs;
using Maentl.SQL.Model;
using Maentl.SQL.Repository;
using Maentl.SQL.Repository.Interface;
using Maentl.SQL.Repository.Tenancy;
using Maentl.SQL.Repository.WorkEntries;
using Maentl.WebApi.Observers;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// The app connects as the restricted role (maentl_app): no DDL, subject to row-level security.
// Connection strings come from user-secrets (local) or the environment (Docker, hosting),
// never from appsettings.json. Fail at startup rather than at the first query.
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException(
        "ConnectionStrings:DefaultConnection is not set. Locally: dotnet user-secrets set " +
        "\"ConnectionStrings:DefaultConnection\" \"...\" --project Maentl. In Docker: set it in .env (see .env.example).");
}

builder.Services.AddDbContext<MaentlDbContext>(options => options
    .UseNpgsql(connectionString, npgsql => npgsql.EnableRetryOnFailure())
    .AddInterceptors(new TenantConnectionInterceptor()));

// CORS: only the origins listed in configuration (Cors:AllowedOrigins), with credentials
// because the browser session is a cookie. No wildcard.
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy => policy
        .WithOrigins(allowedOrigins)
        .WithMethods("GET", "POST", "PUT", "PATCH", "DELETE")
        .WithHeaders("Content-Type", CsrfHeaderMiddleware.HeaderName)
        .AllowCredentials());
});

// Identity, session cookie, OpenIddict, authorization policies, rate limits.
builder.Services.AddAppAuth(builder.Environment, builder.Configuration);

// Business logic
builder.Services.AddScoped<IUserService, UserService>();
builder.Services.AddScoped<IWorkEntryService, WorkEntryService>();
builder.Services.AddScoped<IDocumentService, DocumentService>();
builder.Services.AddScoped<IProjectService, ProjectService>();
builder.Services.AddScoped<ICalendarService, CalendarService>();
builder.Services.AddScoped<IEmailActivityService, EmailActivityService>();

// Effort estimation: one service, one strategy per activity type
builder.Services.AddSingleton<IEffortStrategy, EmailEffortStrategy>();
builder.Services.AddSingleton<IEffortStrategy, CalendarEffortStrategy>();
builder.Services.AddSingleton<IEffortStrategy, DocumentEffortStrategy>();
builder.Services.AddSingleton<IEffortService, EffortService>();

// Repositories
builder.Services.AddScoped<IWorkEntryRepository, WorkEntryRepository>();
builder.Services.AddScoped<IRepository<Document, Guid>, Repository<Document, Guid>>();
builder.Services.AddScoped<IRepository<Project, int>, Repository<Project, int>>();
builder.Services.AddScoped<IRepository<WorkEntry, int>, Repository<WorkEntry, int>>();

// Real-time notifications, per tenant
builder.Services.AddScoped<IWorkObserver, SignalRWorkObserver>();
builder.Services.AddScoped<WorkObserverHubBridge>();
builder.Services.AddSignalR();

builder.Services.AddControllers();
builder.Services.AddOpenApi();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    // Migrations and demo data. Other environments run migrations as a separate, reviewed step.
    await DevSeeder.RunAsync(app);
    app.MapOpenApi().AllowAnonymous(); // /openapi/v1.json, source for the generated TypeScript client
}
else
{
    using var scope = app.Services.CreateScope();
    await OpenIddictSetup.RegisterClientsAsync(scope.ServiceProvider, app.Configuration);
}

// Order matters: CORS, CSRF check, rate limits, authentication, authorization, endpoints.
app.UseCors();
app.UseMiddleware<CsrfHeaderMiddleware>();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapBffEndpoints();
app.MapOpenIddictEndpoints();
app.MapControllers();
app.MapHub<WorkObserverHub>("/hubs/work");

app.Run();

// Lets the integration tests start the app with WebApplicationFactory<Program>.
public partial class Program;
