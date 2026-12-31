using System.Text.Json.Serialization;
using BL.Clients;
using BL.Import;
using BL.Interfaces;
using BL.Services;
using BL.Work;
using Maentl.Auth;
using Maentl.Commands;
using Maentl.Features;
using Maentl.Hubs;
using Maentl.Infrastructure;
using Maentl.SQL.Repository;
using Maentl.SQL.Repository.Tenancy;
using Microsoft.EntityFrameworkCore;


// Before anything builds a regex: a time limit for the ones libraries make (ours set their own).
DTO.RegexTimeout.SetProcessDefault();
// A command for whoever runs the server (making a firm) instead of the web server. Its words are not settings.
var command = !BuildTime.GeneratingOpenApi && FirmCommands.IsCommand(args);
var builder = WebApplication.CreateBuilder(command ? [] : args);
if (command) builder.Logging.SetMinimumLevel(LogLevel.Warning).AddFilter(null, LogLevel.Warning);
builder.AddHttpHardening();

// The app connects as the restricted role (maentl_app): no DDL, subject to row-level security.
// Connection strings come from user-secrets (local) or the environment (Docker, hosting),
// never from appsettings.json. Fail at startup rather than at the first query.
// The build also runs this file to write the OpenAPI document (GetDocument.Insider); it never
// connects to a database, so a placeholder connection string is enough there.
var generatingOpenApi = BuildTime.GeneratingOpenApi;
var connectionString = generatingOpenApi
    ? "Host=localhost;Database=openapi"
    : builder.Configuration.GetConnectionString("DefaultConnection");
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException(
        "ConnectionStrings:DefaultConnection is not set. Locally: dotnet user-secrets set " +
        "\"ConnectionStrings:DefaultConnection\" \"...\" --project Maentl. In Docker: set it in .env (see .env.example).");
}
if (!OpenIddictSetup.IsLocal(builder.Environment))
    connectionString = DatabaseTls.Require(connectionString, "ConnectionStrings:DefaultConnection");

connectionString = DatabasePool.Limit(connectionString, builder.Configuration.GetValue("Database:MaxConnections", DatabasePool.MaxConnections));

builder.Services.AddDbContext<MaentlDbContext>(options => options
    .UseNpgsql(connectionString, npgsql => npgsql.EnableRetryOnFailure(maxRetryCount: 3, maxRetryDelay: TimeSpan.FromSeconds(2), errorCodesToAdd: null))
    .AddInterceptors(new TenantConnectionInterceptor()));

// CORS: only the origins listed in configuration (Cors:AllowedOrigins), with credentials
// because the browser session is a cookie. No wildcard.
var origins = new SiteOrigins(builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [], OpenIddictSetup.IsLocal(builder.Environment));
builder.Services.AddSingleton(origins);
builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy => policy
        .WithOrigins(origins.Allowed)
        .WithMethods("GET", "POST", "PUT", "PATCH", "DELETE")
        .WithHeaders("Content-Type", CsrfHeaderMiddleware.HeaderName)
        .AllowCredentials());
});

// Identity, session cookie, OpenIddict, authorization policies, rate limits.
builder.Services.AddAppAuth(builder.Environment, builder.Configuration);

// Business logic
builder.Services.AddScoped<IUserService, UserService>();
builder.Services.AddScoped<ITeamService, TeamService>();
builder.Services.AddScoped<BL.Firms.ISetupService, BL.Firms.SetupService>();
builder.Services.AddScoped<BL.Access.ITimeScopeService, BL.Access.TimeScopeService>();
builder.Services.AddScoped<IClientService, ClientService>();
builder.Services.AddScoped<IClientImportService, ClientImportService>();
builder.Services.AddScoped<IServiceTypeService, ServiceTypeService>();
builder.Services.AddScoped<IDossierService, DossierService>();
builder.Services.AddScoped<IActivityService, ActivityService>();
builder.Services.AddScoped<BL.Suggestions.ISuggestionService, BL.Suggestions.SuggestionService>();
builder.Services.AddScoped<ITimeEntryService, TimeEntryService>();
builder.Services.AddScoped<BL.Suggestions.IAccuracyService, BL.Suggestions.AccuracyService>();
builder.Services.AddScoped<BL.Suggestions.IPilotReportService, BL.Suggestions.PilotReportService>();
builder.Services.AddScoped<ITimeOverviewService, TimeOverviewService>();
builder.Services.AddScoped<ITimeExportService, TimeExportService>();
builder.Services.AddScoped<BL.Privacy.ICapturePauseService, BL.Privacy.CapturePauseService>();
builder.Services.AddScoped<BL.Privacy.IMyDataService, BL.Privacy.MyDataService>();

// The firm's own Microsoft 365. A half-finished configuration stops the start, not the first person who connects.
var microsoftApp = generatingOpenApi ? null : MicrosoftApp.Load(builder.Configuration, OpenIddictSetup.IsLocal(builder.Environment));
builder.Services.AddSingleton<Microsoft.Identity.Client.IMsalHttpClientFactory>(_ => new MicrosoftHttp());
builder.Services.AddSingleton<BL.Microsoft365.IMicrosoftIdentity>(sp => new MicrosoftIdentity(microsoftApp,
    sp.GetRequiredService<Microsoft.Identity.Client.IMsalHttpClientFactory>(), sp.GetRequiredService<ILogger<MicrosoftIdentity>>()));
builder.Services.AddScoped<BL.Microsoft365.IMicrosoft365Service, BL.Microsoft365.Microsoft365Service>();
builder.Services.AddSingleton(sp => new MicrosoftGraph(sp.GetRequiredService<ILogger<MicrosoftGraph>>()));
builder.Services.AddSingleton<BL.Microsoft365.ICalendarSource>(sp => sp.GetRequiredService<MicrosoftGraph>());
builder.Services.AddSingleton<BL.Microsoft365.ISentMailSource>(sp => sp.GetRequiredService<MicrosoftGraph>());
builder.Services.AddSingleton(sp => new BL.Microsoft365.MicrosoftReads(sp.GetRequiredService<TimeProvider>()));
builder.Services.AddScoped<BL.Microsoft365.IMicrosoftDayService, BL.Microsoft365.MicrosoftDayService>();

builder.Services.AddScoped<BL.Audit.IAuditService, BL.Audit.AuditService>();
builder.Services.AddScoped<BL.Devices.IDeviceService, BL.Devices.DeviceService>();
builder.Services.AddScoped<BL.Retention.IFirmSettingsService, BL.Retention.FirmSettingsService>();
builder.Services.AddScoped<BL.Retention.IActivityRetentionService, BL.Retention.ActivityRetentionService>();

// Raw activity is deleted once a day after each firm's retention period (not while writing the OpenAPI document).
builder.Services.AddSingleton<RetentionWorker>();
if (!generatingOpenApi) builder.Services.AddHostedService(sp => sp.GetRequiredService<RetentionWorker>());

// The audit log is checked once a day, and how far it has come is written down outside the database.
var anchorFile = builder.Configuration["Audit:AnchorFile"];
if (string.IsNullOrWhiteSpace(anchorFile))
    anchorFile = OpenIddictSetup.IsLocal(builder.Environment)
        ? Path.Combine(Path.GetTempPath(), "midiora-audit-anchors.jsonl")
        : throw new InvalidOperationException("Audit:AnchorFile is not set (a file outside the database server, on storage that only allows adding).");
builder.Services.AddSingleton<BL.Audit.IAuditAnchorStore>(new FileAuditAnchorStore(anchorFile));
builder.Services.AddScoped<BL.Audit.IAuditChainService, BL.Audit.AuditChainService>();
builder.Services.AddSingleton<AuditAnchorWorker>();
if (!generatingOpenApi) builder.Services.AddHostedService(sp => sp.GetRequiredService<AuditAnchorWorker>());


// Live updates to the web app (the inbox refreshes when new activity arrives), per firm and per user
builder.Services.AddSignalR();
builder.Services.AddSingleton<WorkNotifier>();
builder.Services.AddSingleton<LiveSessions>();
builder.Services.AddSingleton<BL.Access.ILiveSessions>(sp => sp.GetRequiredService<LiveSessions>());

// Errors: business rules and database refusals become problem responses, never stack traces.
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<AppExceptionHandler>();
// A body that is no JSON is the sender's mistake (400), also in Development, where the standard is an error 500.
builder.Services.Configure<RouteHandlerOptions>(o => o.ThrowOnBadRequest = false);

// Enums travel as names ("Hourly", "Draft"), in the API and in the generated client.
// JSON only: one content type per response, in the API and in the generated client.
builder.Services.AddControllers(o => o.Filters.Add(new Microsoft.AspNetCore.Mvc.ProducesAttribute("application/json")))
    .AddJsonOptions(o =>
    {
        o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false)); // "Hourly", never 7
        o.JsonSerializerOptions.NumberHandling = JsonNumberHandling.Strict; // numbers are numbers, not "12"
    });
builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false));
    o.SerializerOptions.NumberHandling = JsonNumberHandling.Strict;
});
builder.Services.AddOpenApi(o => o.AddDocumentTransformer((doc, _, _) =>
{
    doc.Info.Title = "Midiora API";
    doc.Info.Version = "v1";
    doc.Servers = [];
    return Task.CompletedTask;
}));

var app = builder.Build();

if (generatingOpenApi)
{
    // Writing the OpenAPI document at build time: no database work.
}
else if (command && MigrateCommand.Is(args))
{
    Environment.ExitCode = await MigrateCommand.RunAsync(app.Configuration, OpenIddictSetup.IsLocal(app.Environment), Console.Out);
    return;
}
else if (command)
{
    using (var scope = app.Services.CreateScope())
        if (!OpenIddictSetup.IsLocal(app.Environment)) await KeyProtection.RequireEncryptedKeysAsync(scope.ServiceProvider.GetRequiredService<MaentlDbContext>());
    Environment.ExitCode = await FirmCommands.RunAsync(args, app.Services, AuthServiceCollectionExtensions.WebAppOrigins(app.Configuration, app.Configuration["Passkeys:ServerDomain"] ?? "localhost")[0], Console.Out);
    return;
}
#if DEV_TOOLS // not in the build for a server (Maentl.WebApi.csproj)
else if (app.Environment.IsDevelopment())
{
    // Migrations and demo data. Other environments run migrations as a separate, reviewed step.
    await Maentl.Data.DevSeeder.RunAsync(app);
    app.MapOpenApi().AllowAnonymous(); // /openapi/v1.json, also written at build time for the generated client
}
#endif
else
{
    using var scope = app.Services.CreateScope();
    await KeyProtection.RequireEncryptedKeysAsync(scope.ServiceProvider.GetRequiredService<MaentlDbContext>());
    await OpenIddictSetup.RegisterClientsAsync(scope.ServiceProvider, app.Configuration);
}

// Order matters: refused requests and headers, errors, the web app's files, CORS, who opens the live updates, CSRF check, rate limits, authentication, authorization, endpoints.
app.UseHttpHardening();
app.UseExceptionHandler();
app.UseWebApp();
app.UseCors();
app.UseMiddleware<LiveUpdateOriginMiddleware>();
app.UseMiddleware<CsrfHeaderMiddleware>();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapBffEndpoints();
app.MapOpenIddictEndpoints();
app.MapControllers();
app.MapWrongSuggestions(); // the pilot's "This is wrong" button, off unless switched on
// The connection ends when the session it was opened with expires, and at once when that session is ended (LiveSessions).
app.MapHub<WorkObserverHub>("/hubs/work", o => o.CloseOnAuthenticationExpiration = true);

app.Run();

// Lets the integration tests start the app with WebApplicationFactory<Program>.
public partial class Program;
