using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ForgeSuite.BuildingBlocks.Domain;
using ForgeSuite.BuildingBlocks.Identity;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ForgeSuite.BuildingBlocks.Idempotency;

/// <summary>Marks an endpoint that requires an Idempotency-Key, so the OpenAPI document can describe the header.</summary>
public interface IIdempotentEndpointMetadata;

/// <summary>
/// The action requires an Idempotency-Key header (ADR-005). <typeparamref name="TContext"/> is the module DbContext
/// that holds the action's changes and the IdempotencyRecords table; the action's writes must go through it, in the
/// transaction this filter opens.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class IdempotentAttribute<TContext>() : TypeFilterAttribute(typeof(IdempotencyFilter<TContext>)), IIdempotentEndpointMetadata
    where TContext : DbContext;

/// <summary>
/// One transaction around the whole command: look for the key, claim it (insert its row), run the action, store its
/// response, commit. Because the key row and the command's changes commit together, a crash anywhere rolls both back
/// and a retry runs again safely. A request with a key that's already taken:
/// <list type="bullet">
/// <item>same request (same hash) → the stored response is replayed, with <c>Idempotent-Replayed: true</c>;</item>
/// <item>a different request → 422 <c>idempotency.key_reused</c>;</item>
/// <item>the first one still running → SQL Server makes the read or the insert wait for it, then one of the above.</item>
/// </list>
/// The read answers ordinary retries without a failed insert (ISSUE-101); the unique index stays the guarantee when
/// two attempts arrive together.
/// Only successful (2xx) responses are stored. A failure rolls back with everything else, so the key is free again.
/// </summary>
internal sealed class IdempotencyFilter<TContext>(
    TContext db, ICurrentUser currentUser, TimeProvider clock, IOptions<JsonOptions> json, IUrlHelperFactory urlHelperFactory)
    : IAsyncActionFilter
    where TContext : DbContext
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var http = context.HttpContext;
        var cancellationToken = http.RequestAborted;
        var key = IdempotencyKey.Parse(http.Request.Headers[IdempotencyKey.HeaderName].ToString());
        var scope = $"{await currentUser.GetUserIdAsync(cancellationToken):N}:{http.Request.Method} {context.ActionDescriptor.AttributeRouteInfo?.Template}";
        var hash = Fingerprint(context);
        var now = clock.GetUtcNow();
        var records = db.Set<IdempotencyRecord>();

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // A key past its retention is forgotten, so this request runs as new.
        await records.Where(x => x.Scope == scope && x.Key == key && x.ExpiresAtUtc <= now).ExecuteDeleteAsync(cancellationToken);

        // A retry after the first attempt finished (the usual case) is answered from the stored record without writing,
        // so nothing fails and EF Core logs no error (ISSUE-101). Only committed records exist: a failure rolls back.
        var stored = await records.AsNoTracking().SingleOrDefaultAsync(x => x.Scope == scope && x.Key == key, cancellationToken);
        if (stored is not null)
        {
            context.Result = ReplayOrRefuse(stored, hash, http.Response);
            return;
        }

        var record = IdempotencyRecord.Start(scope, key, hash, now);
        records.Add(record);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException e) when (e.InnerException is SqlException sql && SqlServerErrors.UniqueViolations.Contains(sql.Number))
        {
            // Two attempts at the same moment: both found nothing, and the unique index let one claim the key. The other
            // waited for that claim to commit (an uncommitted claim makes the insert wait rather than fail) and lands
            // here. Nothing to write: leaving without a commit rolls the transaction back.
            db.Entry(record).State = EntityState.Detached;
            var winner = await records.AsNoTracking().SingleAsync(x => x.Scope == scope && x.Key == key, cancellationToken);
            context.Result = ReplayOrRefuse(winner, hash, http.Response);
            return;
        }

        var executed = await next();
        if (executed.Exception is not null && !executed.ExceptionHandled)
            return; // rolled back; the exception handler writes the error

        var (status, body, location) = Capture(executed);
        if (status is < 200 or > 299)
            return; // a failure isn't remembered: rolled back, and the key can be used again

        record.Complete(status, body, location);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>
    /// SHA-256 of the path and the bound arguments, re-serialised, so whitespace and property order in the body don't
    /// matter. Services and the cancellation token aren't part of the request.
    /// </summary>
    private byte[] Fingerprint(ActionExecutingContext context)
    {
        var arguments = new SortedDictionary<string, object?>(StringComparer.Ordinal);
        foreach (var parameter in context.ActionDescriptor.Parameters)
        {
            var source = parameter.BindingInfo?.BindingSource;
            if (source == BindingSource.Services || source == BindingSource.Special || parameter.ParameterType == typeof(CancellationToken))
                continue;
            arguments[parameter.Name] = context.ActionArguments.TryGetValue(parameter.Name, out var value) ? value : null;
        }

        var request = context.HttpContext.Request;
        var text = $"{request.Method} {request.Path}\n{JsonSerializer.Serialize(arguments, json.Value.JsonSerializerOptions)}";
        return SHA256.HashData(Encoding.UTF8.GetBytes(text));
    }

    /// <summary>The status, JSON body and Location the action's result will produce, so a replay can repeat them.</summary>
    private (int Status, string? Body, string? Location) Capture(ActionExecutedContext context)
    {
        if (context.Result is ObjectResult result)
        {
            var status = result.StatusCode ?? StatusCodes.Status200OK;
            var body = result.Value is null ? null : JsonSerializer.Serialize(result.Value, result.Value.GetType(), json.Value.JsonSerializerOptions);
            return (status, body, Location(context, result));
        }

        if (context.Result is IStatusCodeActionResult { StatusCode: { } code })
            return (code, null, null);

        // Committing a result we can't replay would make the retry answer differently. Fail loudly instead.
        throw new InvalidOperationException(
            $"{context.ActionDescriptor.DisplayName} returned {context.Result?.GetType().Name ?? "no result"}, which an idempotent action can't replay.");
    }

    private string? Location(ActionContext context, ObjectResult result)
    {
        var request = context.HttpContext.Request;
        return result switch
        {
            CreatedResult created => created.Location,
            CreatedAtActionResult created => (created.UrlHelper ?? urlHelperFactory.GetUrlHelper(context))
                .Action(created.ActionName, created.ControllerName, created.RouteValues, request.Scheme, request.Host.ToUriComponent()),
            CreatedAtRouteResult created => (created.UrlHelper ?? urlHelperFactory.GetUrlHelper(context)).Link(created.RouteName, created.RouteValues),
            _ => null,
        };
    }

    /// <summary>The same request gets its stored response again; a different one under the same key is refused (422).</summary>
    private static ContentResult ReplayOrRefuse(IdempotencyRecord stored, byte[] hash, HttpResponse response)
    {
        if (!stored.RequestHash.AsSpan().SequenceEqual(hash))
            throw new DomainUnprocessableException("idempotency.key_reused",
                $"This {IdempotencyKey.HeaderName} was already used for a different request. Use a new key for a new action.");

        return Replay(stored, response);
    }

    private static ContentResult Replay(IdempotencyRecord stored, HttpResponse response)
    {
        response.Headers[IdempotencyKey.ReplayedHeaderName] = "true";
        if (stored.ResponseLocation is not null)
            response.Headers.Location = stored.ResponseLocation;

        return new ContentResult
        {
            StatusCode = stored.ResponseStatusCode,
            Content = stored.ResponseBody,
            ContentType = stored.ResponseBody is null ? null : "application/json; charset=utf-8",
        };
    }
}

file static class SqlServerErrors
{
    // 2601 = duplicate key in a unique index, 2627 = unique constraint violation. Kept out of the generic filter so
    // there's one set, not one per DbContext type.
    public static readonly HashSet<int> UniqueViolations = [2601, 2627];
}
