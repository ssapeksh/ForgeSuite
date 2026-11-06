using ForgeSuite.BuildingBlocks.Concurrency;
using ForgeSuite.BuildingBlocks.Http;
using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.BuildingBlocks.Persistence;
using ForgeSuite.Contracts.Organization;
using ForgeSuite.Modules.DevGate.Api.Contracts;
using ForgeSuite.Modules.DevGate.Application;
using ForgeSuite.Modules.DevGate.Domain;
using ForgeSuite.Modules.DevGate.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ForgeSuite.Modules.DevGate.Api;

/// <summary>
/// API clients and their keys (Phase 4 · P4-1, ADR-006). Admins only (decision 2a). Edits need If-Match (ADR-004);
/// every change writes an admin audit record in the same transaction. A key's plaintext appears in exactly one
/// response, the one that issues it, which is marked Cache-Control: no-store.
/// </summary>
[ApiController]
[Route("api/clients")]
[Authorize(Roles = Roles.Admin)]
public sealed class ClientsController(DevGateDbContext db, IOrganizationDirectory directory, TimeProvider clock) : ControllerBase
{
    private const string ShownOnce = "This is the only time the key is shown. Store it securely now; it can be revoked or rotated, never shown again.";

    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<ClientDto>), StatusCodes.Status200OK)]
    public async Task<IReadOnlyList<ClientDto>> List(CancellationToken cancellationToken) =>
        await ProjectAsync(db.ApiClients.OrderBy(x => x.Name), cancellationToken);

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(ClientDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ClientDto>> GetById(Guid id, CancellationToken cancellationToken)
    {
        var dto = (await ProjectAsync(db.ApiClients.Where(x => x.Id == id), cancellationToken)).SingleOrDefault();
        return dto is null ? NotFound() : WithETag(dto);
    }

    /// <summary>Register a client (default plan: Free). The owner must be an existing ForgeSuite user.</summary>
    [HttpPost]
    [ProducesResponseType(typeof(ClientDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ClientDto>> Create([FromBody] CreateClientDto dto, [FromServices] ClientAdministration admin,
        CancellationToken cancellationToken)
    {
        var client = await admin.RegisterAsync(new ClientInput(dto.Name, dto.Description, dto.OwnerUserId!.Value, dto.ContactEmail), dto.PlanId,
            cancellationToken);
        return CreatedAtAction(nameof(GetById), new { id = client.Id }, await ReadAsync(client.Id, cancellationToken));
    }

    [HttpPut("{id:guid}")]
    [ProducesResponseType(typeof(ClientDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status428PreconditionRequired)]
    public async Task<ClientDto> Update(Guid id, [FromBody] UpdateClientDto dto, [FromServices] ClientAdministration admin,
        CancellationToken cancellationToken)
    {
        await admin.UpdateAsync(id, new ClientInput(dto.Name, dto.Description, dto.OwnerUserId!.Value, dto.ContactEmail), Request.RequiredIfMatch(),
            cancellationToken);
        return await ReadAsync(id, cancellationToken);
    }

    /// <summary>Its keys stop working (checked when a key is used); nothing is deleted. If-Match optional.</summary>
    [HttpPost("{id:guid}/deactivate")]
    [ProducesResponseType(typeof(ClientDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed)]
    public async Task<ClientDto> Deactivate(Guid id, [FromServices] ClientAdministration admin, CancellationToken cancellationToken)
    {
        await admin.SetActiveAsync(id, active: false, Request.OptionalIfMatch(), cancellationToken);
        return await ReadAsync(id, cancellationToken);
    }

    [HttpPost("{id:guid}/reactivate")]
    [ProducesResponseType(typeof(ClientDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed)]
    public async Task<ClientDto> Reactivate(Guid id, [FromServices] ClientAdministration admin, CancellationToken cancellationToken)
    {
        await admin.SetActiveAsync(id, active: true, Request.OptionalIfMatch(), cancellationToken);
        return await ReadAsync(id, cancellationToken);
    }

    /// <summary>Replace the client's scopes with exactly this list (names, e.g. "stock.read").</summary>
    [HttpPut("{id:guid}/scopes")]
    [ProducesResponseType(typeof(ClientDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status428PreconditionRequired)]
    public async Task<ClientDto> SetScopes(Guid id, [FromBody] SetClientScopesDto dto, [FromServices] ClientAdministration admin,
        CancellationToken cancellationToken)
    {
        await admin.SetScopesAsync(id, dto.Scopes.Select(s => s.Trim()).Distinct().ToList(), Request.RequiredIfMatch(), cancellationToken);
        return await ReadAsync(id, cancellationToken);
    }

    [HttpPut("{id:guid}/plan")]
    [ProducesResponseType(typeof(ClientDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status428PreconditionRequired)]
    public async Task<ClientDto> ChangePlan(Guid id, [FromBody] ChangeClientPlanDto dto, [FromServices] ClientAdministration admin,
        CancellationToken cancellationToken)
    {
        await admin.ChangePlanAsync(id, dto.PlanId, Request.RequiredIfMatch(), cancellationToken);
        return await ReadAsync(id, cancellationToken);
    }

    // ---------- Keys (ADR-006) ----------

    /// <summary>The client's keys, newest first: id, hint and status only.</summary>
    [HttpGet("{id:guid}/keys")]
    [ProducesResponseType(typeof(IReadOnlyList<ApiKeyDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<ApiKeyDto>>> Keys(Guid id, CancellationToken cancellationToken)
    {
        if (!await db.ApiClients.AnyAsync(x => x.Id == id, cancellationToken))
            return NotFound();

        var keys = await db.ApiCredentials.AsNoTracking().Where(x => x.ApiClientId == id).OrderByDescending(x => x.CreatedAtUtc).ToListAsync(cancellationToken);
        var keyIds = keys.ToDictionary(k => k.Id, k => k.KeyId);
        var now = clock.GetUtcNow();
        return keys.Select(k => ToDto(k, now, k.ReplacedByCredentialId is { } r && keyIds.TryGetValue(r, out var to) ? to : null)).ToList();
    }

    /// <summary>Issue a key. The response holds the plaintext, once; store it now.</summary>
    [HttpPost("{id:guid}/keys")]
    [ProducesResponseType(typeof(IssuedKeyDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<IssuedKeyDto>> IssueKey(Guid id, [FromBody] IssueKeyDto dto, [FromServices] KeyAdministration keys,
        CancellationToken cancellationToken)
    {
        var issued = await keys.IssueAsync(id, dto.ExpiresAtUtc, cancellationToken);
        return ShowOnce(id, issued, replacedBy: null);
    }

    [HttpPost("{id:guid}/keys/{keyId}/revoke")]
    [ProducesResponseType(typeof(ApiKeyDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ApiKeyDto> RevokeKey(Guid id, string keyId, [FromBody] RevokeKeyDto dto, [FromServices] KeyAdministration keys,
        CancellationToken cancellationToken) =>
        ToDto(await keys.RevokeAsync(id, keyId, dto.Reason, cancellationToken), clock.GetUtcNow(), replacedBy: null);

    /// <summary>A new key replaces this one, which keeps working for the grace period. The response holds the new plaintext, once.</summary>
    [HttpPost("{id:guid}/keys/{keyId}/rotate")]
    [ProducesResponseType(typeof(IssuedKeyDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<IssuedKeyDto>> RotateKey(Guid id, string keyId, [FromBody] RotateKeyDto dto, [FromServices] KeyAdministration keys,
        CancellationToken cancellationToken)
    {
        var issued = await keys.RotateAsync(id, keyId, dto.GraceHours, dto.ExpiresAtUtc, cancellationToken);
        return ShowOnce(id, issued, replacedBy: null);
    }

    /// <summary>Everything done to this client and its keys, newest first.</summary>
    [HttpGet("{id:guid}/audit")]
    [ProducesResponseType(typeof(IReadOnlyList<AdminAuditRecordDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<AdminAuditRecordDto>>> Audit(Guid id, CancellationToken cancellationToken)
    {
        if (!await db.ApiClients.AnyAsync(x => x.Id == id, cancellationToken))
            return NotFound();

        return await db.AdminAuditRecords.AsNoTracking().Where(x => x.ApiClientId == id)
            .OrderByDescending(x => x.OccurredAtUtc).ThenByDescending(x => x.Id)
            .Select(x => new AdminAuditRecordDto(x.Action, x.EntityType, x.EntityId, x.ActorId, x.Details, x.CorrelationId, x.OccurredAtUtc))
            .ToListAsync(cancellationToken);
    }

    private ActionResult<IssuedKeyDto> ShowOnce(Guid clientId, IssuedKey issued, string? replacedBy)
    {
        // The plaintext must not linger in a browser, proxy or HTTP cache.
        Response.Headers.CacheControl = "no-store";
        Response.Headers.Pragma = "no-cache";
        var dto = new IssuedKeyDto(ToDto(issued.Credential, clock.GetUtcNow(), replacedBy), issued.Plaintext, ShownOnce);
        return CreatedAtAction(nameof(Keys), new { id = clientId }, dto);
    }

    private static ApiKeyDto ToDto(ApiCredential key, DateTimeOffset now, string? replacedBy) =>
        new(key.KeyId, ApiKeyFormat.Display(key.KeyId, key.Hint), key.StatusAt(now), key.CreatedAtUtc, key.CreatedBy, key.ExpiresAtUtc,
            key.RevokedAtUtc, key.RevokeReason, replacedBy, key.LastUsedAtUtc);

    private async Task<ClientDto> ReadAsync(Guid id, CancellationToken cancellationToken) =>
        WithETag((await ProjectAsync(db.ApiClients.Where(x => x.Id == id), cancellationToken)).Single());

    private ClientDto WithETag(ClientDto dto)
    {
        Response.SetETag(dto.ETag);
        return dto;
    }

    private async Task<IReadOnlyList<ClientDto>> ProjectAsync(IQueryable<ApiClient> query, CancellationToken cancellationToken)
    {
        var rows = await query.AsNoTracking().Select(x => new
        {
            x.Id, x.Name, x.Description, x.OwnerUserId, x.ContactEmail, x.IsActive, x.CreatedAtUtc, x.UpdatedAtUtc,
            Scopes = x.Scopes.Join(db.ApiScopes, g => g.ApiScopeId, s => s.Id, (_, s) => s.Name).OrderBy(n => n).ToList(),
            Plan = x.Subscriptions.Where(s => s.IsActive)
                .Join(db.SubscriptionPlans, s => s.SubscriptionPlanId, p => p.Id, (_, p) => new { p.Id, p.Code }).FirstOrDefault(),
            Version = EF.Property<byte[]>(x, RowVersionExtensions.PropertyName),
        }).ToListAsync(cancellationToken);

        var owners = await directory.GetDisplayNamesAsync(rows.Select(r => r.OwnerUserId).ToHashSet(), cancellationToken);
        return rows.Select(r => new ClientDto(r.Id, r.Name, r.Description, r.OwnerUserId, owners.GetValueOrDefault(r.OwnerUserId), r.ContactEmail,
            r.IsActive, r.Scopes, r.Plan?.Id, r.Plan?.Code, r.CreatedAtUtc, r.UpdatedAtUtc, EntityTag.Format(r.Version))).ToList();
    }
}
