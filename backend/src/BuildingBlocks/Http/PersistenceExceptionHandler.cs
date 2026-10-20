using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace ForgeSuite.BuildingBlocks.Http;

/// <summary>
/// Races the database caught at SaveChanges (ADR-004) become 409 ProblemDetails instead of 500:
/// <list type="bullet">
/// <item>a rowversion mismatch (someone saved the same row first) → <c>concurrency.conflict</c>;</item>
/// <item>a unique-index violation (e.g. two admins creating the same flow version at once) → <c>conflict.duplicate</c>.</item>
/// </list>
/// Anything else is left to the default handler.
/// </summary>
public sealed class PersistenceExceptionHandler(IProblemDetailsService problemDetails) : IExceptionHandler
{
    // SQL Server: 2601 = duplicate key in a unique index, 2627 = unique/primary key constraint violation.
    private static readonly HashSet<int> UniqueViolations = [2601, 2627];

    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        var (code, detail) = exception switch
        {
            DbUpdateConcurrencyException =>
                ("concurrency.conflict", "Someone else changed this at the same moment, so your change wasn't saved. Reload and try again."),
            DbUpdateException { InnerException: SqlException sql } when UniqueViolations.Contains(sql.Number) =>
                ("conflict.duplicate", "Someone else saved a conflicting change at the same moment, so yours wasn't saved. Reload and try again."),
            _ => (null, null)
        };
        if (code is null)
            return false;

        httpContext.Response.StatusCode = StatusCodes.Status409Conflict;
        return await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            Exception = exception,
            ProblemDetails = new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Conflict",
                Detail = detail,
                Extensions = { ["code"] = code },
            },
        });
    }
}
