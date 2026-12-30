using System.Net;
using System.Net.Http.Json;
using Maentl.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace Maentl.Tests.Integration;

/// <summary>What scripts/load-test.ps1 found, small enough to run every time.</summary>
public sealed class ManyUsersTests(TestApp app) : IClassFixture<TestApp>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task More_requests_than_database_connections_wait_for_their_turn()
    {
        app.SkipIfUnavailable();
        // Its own name, so that it does not share the connections of the other server on this database.
        await using var server = app.Factory.WithWebHostBuilder(b => b
            .UseSetting("Database:MaxConnections", "2")
            .UseSetting("ConnectionStrings:DefaultConnection", app.AppConnection + ";Application Name=few"));
        var sam = server.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        sam.DefaultRequestHeaders.Add("X-CSRF", "1");
        (await sam.PostAsJsonAsync("/bff/login", new { email = TestApp.SamA, password = TestApp.Password }, Ct)).EnsureSuccessStatusCode();
        (await sam.PostAsJsonAsync("/bff/login/mfa", new { code = await app.CurrentTotpAsync(TestApp.SamA) }, Ct)).EnsureSuccessStatusCode();
        var answers = await Task.WhenAll(Enumerable.Range(0, 60).Select(i => i % 2 == 0
            ? sam.GetAsync("/api/dossiers", Ct)
            : sam.PostAsJsonAsync("/api/clients", new { clientNumber = $"M{i}", name = $"Many {i}" }, Ct)));
        Assert.All(answers, a => Assert.True(a.IsSuccessStatusCode, a.StatusCode.ToString()));
        Assert.InRange(await app.ScalarAsync<long>("SELECT count(*) FROM pg_stat_activity WHERE application_name = 'few'"), 1, 2);
    }

    [Fact]
    public void The_limit_leaves_room_in_the_database()
    {
        var limited = new NpgsqlConnectionStringBuilder(DatabasePool.Limit("Host=db;Username=u;Password=p", DatabasePool.MaxConnections));
        Assert.InRange(limited.MaxPoolSize, 2, 48); // two servers during an update, on a database that allows 100
        Assert.Throws<InvalidOperationException>(() => DatabasePool.Limit("Host=db", 0));
    }

    [Fact]
    public async Task No_connection_in_time_says_that_it_is_busy()
    {
        var services = new ServiceCollection().AddLogging().AddProblemDetails().BuildServiceProvider();
        var http = new DefaultHttpContext { RequestServices = services };
        http.Response.Body = new MemoryStream();
        var handler = new AppExceptionHandler(services.GetRequiredService<IProblemDetailsService>(), NullLogger<AppExceptionHandler>.Instance);
        var full = new NpgsqlException("The connection pool has been exhausted", new TimeoutException());
        Assert.True(await handler.TryHandleAsync(http, new RetryLimitExceededException("Gave up", full), Ct));
        Assert.Equal(((int)HttpStatusCode.ServiceUnavailable, "30"), (http.Response.StatusCode, http.Response.Headers.RetryAfter.ToString()));
    }
}
