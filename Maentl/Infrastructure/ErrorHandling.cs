using BL;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Maentl.Infrastructure
{
    /// <summary>
    /// Turns business-rule failures and database refusals into RFC 7807 problem responses
    /// with a safe message. Anything else becomes a generic 500 without internals.
    /// </summary>
    public sealed class AppExceptionHandler(IProblemDetailsService problems, ILogger<AppExceptionHandler> logger) : IExceptionHandler
    {
        public async ValueTask<bool> TryHandleAsync(HttpContext http, Exception exception, CancellationToken cancellationToken)
        {
            var (status, title) = exception switch
            {
                DomainException d => (d.Kind switch
                {
                    DomainErrorKind.NotFound => StatusCodes.Status404NotFound,
                    DomainErrorKind.Conflict => StatusCodes.Status409Conflict,
                    DomainErrorKind.Forbidden => StatusCodes.Status403Forbidden,
                    _ => StatusCodes.Status400BadRequest,
                }, d.Message),
                // Text crafted to make a pattern run long: the input was wrong, the thread is free again.
                System.Text.RegularExpressions.RegexMatchTimeoutException => (StatusCodes.Status400BadRequest, "One of the values is not allowed."),
                // A form that cannot be read (a null character, more fields or longer values than allowed).
                InvalidDataException when http.Request.HasFormContentType => (StatusCodes.Status400BadRequest, "The form could not be read."),
                // Text with a null character in a search: the database cannot hold it.
                PostgresException { SqlState: PostgresErrorCodes.CharacterNotInRepertoire } => (StatusCodes.Status400BadRequest, "One of the values is not allowed."),
                // No connection with the database within the time, also after trying again: too busy, or it is restarting.
                Microsoft.EntityFrameworkCore.Storage.RetryLimitExceededException { InnerException: NpgsqlException { IsTransient: true } } or NpgsqlException { IsTransient: true }
                    => (StatusCodes.Status503ServiceUnavailable, "Midiora is too busy at the moment. Try again in a minute."),
                // Two requests changed or used the same row at once (e.g. one pairing code redeemed twice).
                DbUpdateConcurrencyException => (StatusCodes.Status409Conflict, "This was changed at the same time. Try again."),
                DbUpdateException { InnerException: PostgresException pg } => pg.SqlState switch
                {
                    PostgresErrorCodes.UniqueViolation => (StatusCodes.Status409Conflict, "This already exists."),
                    PostgresErrorCodes.ForeignKeyViolation => (StatusCodes.Status400BadRequest, "A referenced item does not exist."),
                    // A value the API let through and the database did not (ValueChecks): the input was wrong.
                    PostgresErrorCodes.CheckViolation when pg.ConstraintName?.StartsWith("CK_", StringComparison.Ordinal) == true
                        => (StatusCodes.Status400BadRequest, "One of the values is not allowed."),
                    PostgresErrorCodes.StringDataRightTruncation or PostgresErrorCodes.NumericValueOutOfRange or PostgresErrorCodes.CharacterNotInRepertoire
                        => (StatusCodes.Status400BadRequest, "One of the values is not allowed."),
                    PostgresErrorCodes.CheckViolation => (StatusCodes.Status409Conflict, "This change is not allowed."),
                    PostgresErrorCodes.InsufficientPrivilege => (StatusCodes.Status404NotFound, "Not found."),
                    _ => (0, ""),
                },
                _ => (0, ""),
            };

            if (status == 0) return false; // default handler: 500, logged, no details

            if (exception is System.Text.RegularExpressions.RegexMatchTimeoutException timeout)
                logger.LogWarning("A text check ran past its time limit ({Pattern}); refused the request.", timeout.Pattern);
            else if (exception is not DomainException)
                logger.LogWarning(exception, "Refused a request: {Title}", title);

            http.Response.StatusCode = status;
            if (status == StatusCodes.Status503ServiceUnavailable) http.Response.Headers.RetryAfter = "30";
            return await problems.TryWriteAsync(new ProblemDetailsContext
            {
                HttpContext = http,
                Exception = exception,
                ProblemDetails = new ProblemDetails { Status = status, Title = title },
            });
        }
    }
}
