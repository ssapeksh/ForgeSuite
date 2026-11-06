using System.Security.Claims;
using System.Text.Encodings.Web;
using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.Modules.DevGate.Application;
using ForgeSuite.Modules.DevGate.Domain;
using ForgeSuite.Modules.DevGate.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ForgeSuite.Modules.DevGate.Infrastructure.Authentication;

/// <summary>
/// The <c>ApiKey</c> scheme (ADR-018). Runs only on external endpoints (their policy names this scheme), so /api
/// requests never cost a key lookup. Every request reads the key fresh, so a revoke, an expiry or a deactivated client
/// takes effect on the very next call (decision 2a): one seek on the unique KeyId index.
/// </summary>
internal sealed class ApiKeyAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory loggerFactory,
    UrlEncoder encoder,
    DevGateDbContext db,
    IOptions<DevGateOptions> devGate,
    TimeProvider clock,
    IProblemDetailsService problemDetails)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, loggerFactory, encoder)
{
    /// <summary>LastUsedAtUtc is written at most this often per key (decision 8a): "last used" to the minute, not a write per call.</summary>
    public static readonly TimeSpan LastUsedResolution = TimeSpan.FromMinutes(1);

    private KeyRefusal? _refusal;

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        // Checked before the header: a key in a URL is in access logs, proxies and browser history already.
        if (KeyInQueryString())
            return Refuse(KeyRefusal.InQuery, keyId: null);

        if (!Request.Headers.TryGetValue(ExternalApi.HeaderName, out var presented))
            return AuthenticateResult.NoResult();
        if (presented.Count != 1 || !ApiKeyFormat.TryParse(presented[0], out var keyId, out var secret))
            return Refuse(KeyRefusal.Malformed, keyId: null); // nothing of what was sent is logged: it may be a whole key

        var now = clock.GetUtcNow();
        var found = await FindAsync(keyId, Context.RequestAborted);
        var refusal = ApiKeyCheck.Check(found?.Credential, found?.ClientIsActive ?? false, found?.RateLimit is not null, secret,
            devGate.Value.Pepper, now);
        if (refusal is not null)
            return Refuse(refusal.Value, keyId);

        var (credential, clientName, _, scopes, planCode, rateLimit) = found!;
        await TouchAsync(credential, now, Context.RequestAborted);

        Context.Features.Set(new ExternalCaller(credential.ApiClientId, clientName, credential.Id, credential.KeyId, credential.Hint,
            credential.ExpiresAtUtc, scopes, planCode!, rateLimit!));
        Claim[] claims =
        [
            new(ExternalClaimNames.ClientId, credential.ApiClientId.ToString()),
            new(ExternalClaimNames.KeyId, credential.KeyId),
            .. scopes.Select(s => new Claim(ExternalClaimNames.Scope, s)),
        ];
        var identity = new ClaimsIdentity(claims, ExternalApi.Scheme, ExternalClaimNames.ClientId, roleType: null);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name));
    }

    /// <summary>401 for every refused or missing key, worded the same whatever the reason (decision 3a); 400 for a key in the URL.</summary>
    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        if (_refusal == KeyRefusal.InQuery)
            return WriteProblemAsync(StatusCodes.Status400BadRequest, "Bad Request", "api_key.in_query",
                $"Send the API key in the {ExternalApi.HeaderName} header, never in the URL. Treat this key as exposed: rotate it.");

        Response.Headers.WWWAuthenticate = $"{ExternalApi.Scheme} header=\"{ExternalApi.HeaderName}\"";
        return WriteProblemAsync(StatusCodes.Status401Unauthorized, "Unauthorized", "api_key.invalid",
            $"Send a valid API key in the {ExternalApi.HeaderName} header.");
    }

    /// <summary>403 naming the scope(s) the client lacks: the endpoint's own requirement, nothing about the key.</summary>
    protected override Task HandleForbiddenAsync(AuthenticationProperties properties)
    {
        var granted = Context.Features.Get<ExternalCaller>()?.Scopes ?? [];
        var missing = (Context.GetEndpoint()?.Metadata.GetOrderedMetadata<RequireScopeAttribute>() ?? [])
            .Select(s => s.Scope).Except(granted).Distinct().ToList();
        if (missing.Count == 0)
            return WriteProblemAsync(StatusCodes.Status403Forbidden, "Forbidden", "api_key.forbidden", "This client may not call this endpoint.");

        return WriteProblemAsync(StatusCodes.Status403Forbidden, "Forbidden", "scope.missing",
            $"This client needs the {string.Join(", ", missing.Select(s => $"'{s}'"))} scope. Ask a ForgeSuite administrator to grant it.",
            ("requiredScopes", missing));
    }

    private AuthenticateResult Refuse(KeyRefusal refusal, string? keyId)
    {
        _refusal = refusal;
        Logger.LogInformation("API key refused: {Reason} (key id {KeyId})", refusal, keyId ?? "-");
        return AuthenticateResult.Fail("The API key was refused.");
    }

    private bool KeyInQueryString() =>
        Request.Query.Any(q => q.Key.StartsWith(ApiKeyFormat.Prefix, StringComparison.Ordinal)
                               || q.Value.Any(v => v?.StartsWith(ApiKeyFormat.Prefix, StringComparison.Ordinal) == true));

    /// <summary>The key with everything the request needs: one query (client, granted scopes, the active plan's limit).</summary>
    private async Task<KeyLookup?> FindAsync(string keyId, CancellationToken cancellationToken)
    {
        var row = await (
                from credential in db.ApiCredentials.AsNoTracking()
                where credential.KeyId == keyId
                join client in db.ApiClients on credential.ApiClientId equals client.Id
                select new
                {
                    Credential = credential,
                    client.Name,
                    client.IsActive,
                    Scopes = (from grant in db.ApiClientScopes
                              where grant.ApiClientId == client.Id
                              join scope in db.ApiScopes on grant.ApiScopeId equals scope.Id
                              orderby scope.Name
                              select scope.Name).ToList(),
                    Plan = (from subscription in db.ApiClientSubscriptions
                            where subscription.ApiClientId == client.Id && subscription.IsActive
                            join plan in db.SubscriptionPlans on subscription.SubscriptionPlanId equals plan.Id
                            join policy in db.RateLimitPolicies on plan.RateLimitPolicyId equals policy.Id
                            select new { plan.Code, PolicyId = policy.Id, policy.Algorithm, policy.PermitLimit, policy.WindowSeconds })
                        .FirstOrDefault(),
                })
            .SingleOrDefaultAsync(cancellationToken);

        if (row is null)
            return null;
        var limit = row.Plan is { } p ? new RateLimitSpec(p.PolicyId, p.Algorithm, p.PermitLimit, p.WindowSeconds) : null;
        return new KeyLookup(row.Credential, row.Name, row.IsActive, row.Scopes, row.Plan?.Code, limit);
    }

    /// <summary>
    /// A guarded UPDATE, no tracking: only if the stored time is older than <see cref="LastUsedResolution"/>, so
    /// concurrent calls write it once. It also bumps the row version; an admin revoking in that same instant gets a 409.
    /// </summary>
    private async Task TouchAsync(ApiCredential credential, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var cutoff = now - LastUsedResolution;
        if (credential.LastUsedAtUtc > cutoff)
            return;
        await db.ApiCredentials
            .Where(x => x.Id == credential.Id && (x.LastUsedAtUtc == null || x.LastUsedAtUtc <= cutoff))
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.LastUsedAtUtc, now), cancellationToken);
    }

    private async Task WriteProblemAsync(int status, string title, string code, string detail, (string Name, object Value)? extra = null)
    {
        Response.StatusCode = status;
        var problem = new ProblemDetails { Status = status, Title = title, Detail = detail, Extensions = { ["code"] = code } };
        if (extra is { } field)
            problem.Extensions[field.Name] = field.Value;
        await problemDetails.WriteAsync(new ProblemDetailsContext { HttpContext = Context, ProblemDetails = problem });
    }

    private sealed record KeyLookup(
        ApiCredential Credential, string ClientName, bool ClientIsActive, List<string> Scopes, string? PlanCode, RateLimitSpec? RateLimit);
}
