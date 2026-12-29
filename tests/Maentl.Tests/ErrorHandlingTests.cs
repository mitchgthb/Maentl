using Maentl.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace Maentl.Tests;

/// <summary>Input nothing can read is the sender's mistake (400); the same exception anywhere else stays ours (500).</summary>
public sealed class ErrorHandlingTests
{
    private sealed class NoBody : IProblemDetailsService
    {
        public ValueTask WriteAsync(ProblemDetailsContext context) => ValueTask.CompletedTask;
        public ValueTask<bool> TryWriteAsync(ProblemDetailsContext context) => ValueTask.FromResult(true);
    }

    private static async Task<int> StatusAsync(Exception exception, string? contentType = null)
    {
        var http = new DefaultHttpContext();
        http.Request.ContentType = contentType;
        var handled = await new AppExceptionHandler(new NoBody(), NullLogger<AppExceptionHandler>.Instance)
            .TryHandleAsync(http, exception, TestContext.Current.CancellationToken);
        return handled ? http.Response.StatusCode : 500;
    }

    [Fact]
    public async Task Unreadable_input_is_refused_and_not_our_failure()
    {
        Assert.Equal(400, await StatusAsync(new InvalidDataException("form"), "application/x-www-form-urlencoded"));
        Assert.Equal(500, await StatusAsync(new InvalidDataException("something of ours")));
        Assert.Equal(400, await StatusAsync(new PostgresException("null character", "ERROR", "ERROR", PostgresErrorCodes.CharacterNotInRepertoire)));
        Assert.Equal(500, await StatusAsync(new PostgresException("other", "ERROR", "ERROR", PostgresErrorCodes.SyntaxError)));
    }
}
