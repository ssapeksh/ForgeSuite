using ForgeSuite.BuildingBlocks.Domain;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace ForgeSuite.BuildingBlocks.Http;

/// <summary>
/// Turns domain rule failures into ProblemDetails with the right status (409, 403, 404, 400, 412, 422, 428) and an
/// extra "code" field. Any other exception is left to the default handler, which returns 500.
/// </summary>
public sealed class DomainExceptionHandler(IProblemDetailsService problemDetails) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is not DomainException domain)
            return false;

        var (status, title) = domain switch
        {
            DomainForbiddenException => (StatusCodes.Status403Forbidden, "Forbidden"),
            DomainNotFoundException => (StatusCodes.Status404NotFound, "Not Found"),
            DomainValidationException => (StatusCodes.Status400BadRequest, "Bad Request"),
            DomainPreconditionFailedException => (StatusCodes.Status412PreconditionFailed, "Precondition Failed"),
            DomainPreconditionRequiredException => (StatusCodes.Status428PreconditionRequired, "Precondition Required"),
            DomainUnprocessableException => (StatusCodes.Status422UnprocessableEntity, "Unprocessable Content"),
            _ => (StatusCodes.Status409Conflict, "Conflict"),
        };

        var problem = new ProblemDetails
        {
            Status = status,
            Title = title,
            Detail = domain.Message,
            Extensions = { ["code"] = domain.Code },
        };
        foreach (var (name, value) in domain.Extensions)
            problem.Extensions.TryAdd(name, value); // never replaces "code" (or anything already there)

        httpContext.Response.StatusCode = status;
        return await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            Exception = exception,
            ProblemDetails = problem,
        });
    }
}
