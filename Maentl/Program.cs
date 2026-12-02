using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using BL.Effort;
using BL.Services;
using BL.Observers;
using Maentl.SQL.Repository;
using Maentl.SQL.Repository.Users;
using Maentl.SQL.Model;
using Maentl.WebApi.Observers;
using BL.Interfaces;
using Maentl.Auth;
using Maentl.Hubs;
using Enums;
using Maentl.SQL.Repository.WorkEntries;
using Maentl.SQL.Repository.Interface; // SignalRWorkObserver lives here

var builder = WebApplication.CreateBuilder(args);

// Connection string comes from user-secrets (local) or the environment (Docker, hosting);
// never from appsettings.json. Fail at startup rather than at the first query.
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException(
        "ConnectionStrings:DefaultConnection is not set. Locally: dotnet user-secrets set " +
        "\"ConnectionStrings:DefaultConnection\" \"...\" --project Maentl. In Docker: set it in .env (see .env.example).");
}

builder.Services.AddDbContext<MaentlDbContext>(options =>
    options.UseNpgsql(connectionString, npgsql => npgsql.EnableRetryOnFailure()));

// CORS: only the origins listed in configuration (Cors:AllowedOrigins), with credentials
// because the browser session is a cookie. No wildcard.
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy => policy
        .WithOrigins(allowedOrigins)
        .WithMethods("GET", "POST", "PUT", "PATCH", "DELETE")
        .WithHeaders("Content-Type", "X-CSRF")
        .AllowCredentials());
});

// Register Business Logic services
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


// Register Repository
builder.Services.AddScoped<IUserRepository, UserRepository>();
builder.Services.AddScoped<IWorkEntryRepository, WorkEntryRepository>();
builder.Services.AddScoped<IRepository<Document, Guid>, Repository<Document, Guid>>();
builder.Services.AddScoped<IRepository<Project, int>, Repository<Project, int>>();
builder.Services.AddScoped<IRepository<WorkEntry, int>, Repository<WorkEntry, int>>();



// SignalR Observer pattern
builder.Services.AddScoped<IWorkObserver, SignalRWorkObserver>();
builder.Services.AddScoped<WorkObserverHubBridge>();
builder.Services.AddSignalR();

// OpenAPI (built-in generator; document served in Development only) & Auth
builder.Services.AddControllers();
builder.Services.AddOpenApi();

// TEMPORARY until week 2 (OpenIddict + BFF): the fake handler signs every request in as a test user.
// It is registered in Development only, so a non-development build has no way to authenticate.
if (!builder.Environment.IsDevelopment())
{
    throw new InvalidOperationException(
        "Real authentication is not implemented yet; the API may only run in the Development environment.");
}
// TEMPORARY until week 2 (OpenIddict + BFF): the fake handler signs every request in as a test user.
// It is registered in Development only, so a non-development build has no way to authenticate.
if (!builder.Environment.IsDevelopment())
{
    throw new InvalidOperationException(
        "Real authentication is not implemented yet; the API may only run in the Development environment.");
}
builder.Services.AddAuthentication("FakeScheme")
    .AddScheme<AuthenticationSchemeOptions, FakeAuthenticationHandler>("FakeScheme", null);
builder.Services.AddAuthorization();

var app = builder.Build();

// Development only: apply migrations and seed demo data on startup.
// Other environments run migrations as a separate, reviewed deployment step.
if (app.Environment.IsDevelopment())
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<MaentlDbContext>();
    db.Database.Migrate();

    // Seed users
    if (!db.Users.Any())
    {
        db.Users.AddRange(
            new User { DisplayName = "Alice Test", Email = "alice@example.com", Role = UserRole.Consultant },
            new User { DisplayName = "Bob Mock", Email = "bob@example.com", Role = UserRole.Manager }
        );
    }

    // Seed projects
    if (!db.Projects.Any())
    {
        db.Projects.Add(new Project
        {
            Name = "Client Audit 2025",
            Description = "Annual audit for client X",
            OwnerEmail = "bob@example.com",
            Status = ProjectStatus.Active,
            Deadline = DateTime.UtcNow.AddDays(30),
            CreatedBy = "seed",
            ModifiedBy = "seed"
        });
    }

    // Seed documents
    if (!db.Documents.Any())
    {
        db.Documents.Add(new Document
        {
            Title = "Kickoff Document",
            Description = "Meeting notes",
            FilePath = "https://sharepoint.com/docs/kickoff.pdf",
            SourceSystem = SourceSystem.SharePoint,
            Type = DocumentType.PDF,
            CreatedBy = "alice@example.com",
            CreatedAt = DateTime.UtcNow,
            ModifiedBy = "seed"
        });
    }

    // Seed calendar event
    if (!db.CalendarEvents.Any())
    {
        db.CalendarEvents.Add(new CalendarEvent
        {
            Subject = "Project Kickoff",
            Location = "Teams",
            StartTime = DateTime.UtcNow.AddDays(-1).AddHours(10),
            EndTime = DateTime.UtcNow.AddDays(-1).AddHours(11),
            OrganizerEmail = "bob@example.com",
            AttendeeEmail = "alice@example.com",
            UserEmail = "alice@example.com",
            SourceSystem = SourceSystem.Outlook,
            CreatedBy = "seed",
            ModifiedBy = "seed"
        });
    }

    // Seed email activity
    if (!db.EmailActivities.Any())
    {
        db.EmailActivities.Add(new EmailActivity
        {
            Id = Guid.NewGuid(),
            MessageId = "MSG-001",
            Sender = "manager@example.com",
            Recipient = "alice@example.com",
            Subject = "Final report submission required",
            SentAt = DateTime.UtcNow.AddDays(-2),
            EstimatedEffortMinutes = 45,
            ParsingStrategy = "KeywordWeighted",
            Tags = "report,deadline,finance",
            UserEmail = "alice@example.com",
            WorkEntryId = null, // or set to a valid work entry id

            CreatedAt = DateTime.UtcNow,
            ModifiedAt = DateTime.UtcNow,
            CreatedBy = "seed",
            ModifiedBy = "seed"
        });
    }

    await db.SaveChangesAsync();
}


// HTTP pipeline. Order matters: CORS must run before authentication and endpoints.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi(); // /openapi/v1.json, source for the generated TypeScript client
}

app.UseCors();
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapHub<WorkObserverHub>("/hubs/work");

app.Run();
