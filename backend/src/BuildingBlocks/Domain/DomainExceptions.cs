namespace ForgeSuite.BuildingBlocks.Domain;

/// <summary>
/// A business rule said no. The host maps subclasses to HTTP status codes and ProblemDetails,
/// carrying <see cref="Code"/> so clients can react without parsing messages.
/// </summary>
public abstract class DomainException(string code, string message) : Exception(message)
{
    /// <summary>Stable, machine-readable error code, e.g. "department.cycle".</summary>
    public string Code { get; } = code;

    /// <summary>
    /// Extra machine-readable fields for the ProblemDetails body, e.g. the lines that are short (P5-2). Names are
    /// camelCase; "code" and the standard ProblemDetails names are reserved and never overwritten.
    /// </summary>
    public IReadOnlyDictionary<string, object?> Extensions { get; init; } = new Dictionary<string, object?>();
}

/// <summary>The request conflicts with the current state of the data (HTTP 409).</summary>
public sealed class DomainRuleViolationException(string code, string message) : DomainException(code, message);

/// <summary>The caller is authenticated but this rule forbids them from doing it (HTTP 403).</summary>
public sealed class DomainForbiddenException(string code, string message) : DomainException(code, message);

/// <summary>The input refers to something invalid, e.g. an unknown code in the request body (HTTP 400).</summary>
public sealed class DomainValidationException(string code, string message) : DomainException(code, message);

/// <summary>The thing being acted on doesn't exist (HTTP 404).</summary>
public sealed class DomainNotFoundException(string code, string message) : DomainException(code, message);

/// <summary>The caller's If-Match no longer matches: someone changed it since they read it (HTTP 412, ADR-004).</summary>
public sealed class DomainPreconditionFailedException(string code, string message) : DomainException(code, message);

/// <summary>This change needs an If-Match header, so it can't silently overwrite a newer version (HTTP 428, ADR-004).</summary>
public sealed class DomainPreconditionRequiredException(string code, string message) : DomainException(code, message);

/// <summary>The request is well-formed but can't be processed as sent, e.g. an Idempotency-Key reused for a different request (HTTP 422, ADR-005).</summary>
public sealed class DomainUnprocessableException(string code, string message) : DomainException(code, message);
