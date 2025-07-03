using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Maentl.BL.Services;
using Maentl.BL.Observers;
using Maentl.SQL.Repository;
using Maentl.SQL.Repository.Users;
using Maentl.SQL.Model;
using Maentl.WebApi.Observers;
using Maentl.BL.Interfaces;
using Maentl.Auth;
using Maentl.Hubs;
using Maentl.Enums;
using Maentl.SQL.Repository.WorkEntries;
using Maentl.SQL.Repository.Interface;
using Maentl.BL.Strategy;
using Maentl.BL.Processors;
using Maentl.DTO;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Identity.Web;
using Maentl.BL.Strategy.Email; // SignalRWorkObserver lives here
using Maentl.AI.Clients;
using Maentl.AI.Enrichers;
using Maentl.AI.Interfaces;
using Maentl.AI.Sanitizers;
using Maentl.SQL.Data;


var builder = WebApplication.CreateBuilder(args);

// Use MaentlDbContext from SQL.Repository
builder.Services.AddDbContext<MaentlDbContext>(options =>
options.UseSqlServer(
builder.Configuration.GetConnectionString("DefaultConnection"),
        sqlOptions => sqlOptions.EnableRetryOnFailure()
    )
);

// Register Business Logic services
builder.Services.AddScoped<IUserService, UserService>();
builder.Services.AddScoped<IWorkEntryService, WorkEntryService>();
builder.Services.AddScoped<IDocumentService, DocumentService>();
builder.Services.AddScoped<IProjectService, ProjectService>();
builder.Services.AddScoped<ICalendarService, CalendarService>();
builder.Services.AddScoped<ICustomerService, CustomerService>();
builder.Services.AddScoped<IContactService, ContactService>();
builder.Services.AddScoped<IEmailActivityService, EmailActivityService>();
builder.Services.AddScoped<IDocumentService, DocumentService>();
builder.Services.AddScoped<ISharePointService, SharePointService>();
builder.Services.AddScoped<IEffortService, EffortService>();
builder.Services.AddScoped<IEmailAttachmentService, EmailAttachmentService>();
builder.Services.AddScoped<IEmailClassifierService, EmailClassifierService>();
builder.Services.AddScoped<IActivityProcessor<EmailActivityDto>, EmailActivityProcessor>();
builder.Services.AddScoped<IEmailWorkTypeClassifierStrategy, KeywordBasedWorkTypeClassifier>();
builder.Services.AddScoped<IEmailComplexityEvaluatorStrategy, BasicComplexityEvaluator>();
builder.Services.AddScoped<IGraphServiceFactory, GraphServiceFactory>();
builder.Services.AddScoped<IEmailService, EmailService>();

// Register AI services
builder.Services.AddScoped<IOpenAIClient, OpenAIClient>();  // Using standard OpenAI API, not Azure OpenAI
builder.Services.AddScoped<IEmailSanitizer, EmailSanitizer>();
builder.Services.AddScoped<IEmailWorkEntryEnricher, LlmEmailWorkEntryEnricher>();

// Register SharePoint services
if (builder.Environment.IsDevelopment())
{
    // Use mock client for development
    builder.Services.AddScoped<ISharePointClient, MockSharePointClient>();
}
else
{
    // Use real Graph-based client for production
    builder.Services.AddScoped<ISharePointClient, GraphSharePointClient>();
}
builder.Services.AddScoped<ISharePointSyncService, SharePointSyncService>();

// Configure DocumentRouter with PostgreSQL vector store
builder.Services.AddDocumentRouter(options => 
{
    options.OpenAIApiKey = builder.Configuration["OpenAI:ApiKey"];
    
    // In development, use in-memory vector store for simplicity
    if (builder.Environment.IsDevelopment())
    {
        options.UseInMemoryVectorStore = true;
        options.MockSharePointClient = true;
    }
    else 
    {
        // In production, use PostgreSQL vector store
        options.PostgreSqlConnectionString = builder.Configuration.GetConnectionString("VectorDb");
        options.UseInMemoryVectorStore = false;
        
        // Use the already registered SharePoint client
        options.SharePointClientFactory = sp => sp.GetRequiredService<ISharePointClient>();
    }
});

// Configure logging for AI services
builder.Services.AddLogging(configure => configure.AddConsole().AddDebug());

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

// Swagger & Auth
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddMicrosoftIdentityWebApi(builder.Configuration.GetSection("AzureAd"))
    .EnableTokenAcquisitionToCallDownstreamApi()
    .AddMicrosoftGraph()
    .AddInMemoryTokenCaches();

builder.Services.AddAuthorization();
builder.Services.AddHttpContextAccessor();

// CORS: Allow frontend dev server
builder.Services.AddCors(options =>
{
    options.AddPolicy("DevPolicy", builder =>
    {
        builder.WithOrigins("http://localhost:5173")
               .AllowAnyMethod()
               .AllowAnyHeader()
               .AllowCredentials();
    });
});


//builder.Services.AddAuthentication("FakeScheme")
//    .AddScheme<AuthenticationSchemeOptions, FakeAuthenticationHandler>("FakeScheme", null);
//builder.Services.AddAuthorization();

var app = builder.Build();

// Apply migrations
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<MaentlDbContext>();
    db.Database.Migrate();
}


// HTTP pipeline
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

// CORS: Allow frontend dev server
app.UseCors("DevPolicy");

app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();

// Map SignalR hubs (optional)
app.MapHub<WorkObserverHub>("/hubs/work");

// Seed the database in development environment
if (app.Environment.IsDevelopment())
{
    using (var scope = app.Services.CreateScope())
    {
        var services = scope.ServiceProvider;
        try
        {
            var context = services.GetRequiredService<Maentl.SQL.Repository.MaentlDbContext>();
            DataSeeder.Initialize(context);
        }
        catch (Exception ex)
        {
            var logger = services.GetRequiredService<ILogger<Program>>();
            logger.LogError(ex, "An error occurred while seeding the database.");
        }
    }
}

app.Run();
