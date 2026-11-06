using System.Text.Json;
using ForgeSuite.BuildingBlocks.Concurrency;
using ForgeSuite.BuildingBlocks.Domain;
using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.Contracts.Organization;
using ForgeSuite.Modules.DevGate.Domain;
using Microsoft.Extensions.Options;

namespace ForgeSuite.Modules.DevGate.Application;

/// <summary>What the use cases need from persistence; implemented in Infrastructure.</summary>
public interface IDevGateStore
{
    /// <summary>The client with its scopes and subscriptions, tracked for a command; null if it doesn't exist.</summary>
    Task<ApiClient?> FindClientAsync(Guid id, CancellationToken cancellationToken);

    Task<bool> ClientNameTakenAsync(string name, Guid? exceptId, CancellationToken cancellationToken);
    Task<IReadOnlyList<ApiScope>> ScopesAsync(CancellationToken cancellationToken);
    Task<SubscriptionPlan?> FindPlanAsync(int id, CancellationToken cancellationToken);
    Task<ApiCredential?> FindKeyAsync(Guid clientId, string keyId, CancellationToken cancellationToken);

    /// <summary>412 concurrency.stale when <paramref name="ifMatch"/> isn't the client's current version (ADR-004).</summary>
    void EnsureVersion(ApiClient client, IfMatch? ifMatch);

    void Add(ApiClient client);
    void Add(ApiCredential credential);
    void Add(AdminAuditRecord record);
    Task SaveChangesAsync(CancellationToken cancellationToken);
}

/// <summary>The current request's correlation id, for the audit trail (null outside a request).</summary>
public interface ICorrelationId
{
    string? Current { get; }
}

/// <summary>
/// Writes admin audit records into the same unit of work as the change (one SaveChanges, one transaction). Details are
/// small JSON objects; nothing secret is ever passed in (keys appear as id and hint).
/// </summary>
public sealed class AuditTrail(IDevGateStore store, ICorrelationId correlation, TimeProvider clock)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public void Record(AdminAuditAction action, string entityType, string entityId, Guid clientId, Guid actorId, object details) =>
        store.Add(new AdminAuditRecord(action, entityType, entityId, clientId, actorId, JsonSerializer.Serialize(details, Json),
            correlation.Current, clock.GetUtcNow()));
}

public sealed record ClientInput(string Name, string? Description, Guid OwnerUserId, string ContactEmail);

/// <summary>Registering and maintaining API clients: admins only (Phase 4 decision 2a), every change audited.</summary>
public sealed class ClientAdministration(
    IDevGateStore store, AuditTrail audit, ICurrentUser currentUser, IOrganizationDirectory directory, TimeProvider clock)
{
    private const string Entity = nameof(ApiClient);

    public async Task<ApiClient> RegisterAsync(ClientInput input, int? planId, CancellationToken cancellationToken)
    {
        var me = await currentUser.GetUserIdAsync(cancellationToken);
        await RequireOwnerAsync(input.OwnerUserId, cancellationToken);
        await RequireFreeNameAsync(input.Name, null, cancellationToken);
        var plan = await RequirePlanAsync(planId ?? SubscriptionPlan.FreeId, cancellationToken);

        var client = ApiClient.Register(input.Name, input.Description, input.OwnerUserId, input.ContactEmail, plan, clock);
        store.Add(client);
        audit.Record(AdminAuditAction.ClientCreated, Entity, client.Id.ToString(), client.Id, me,
            new { client.Name, client.OwnerUserId, client.ContactEmail, plan = plan.Code });
        await store.SaveChangesAsync(cancellationToken);
        return client;
    }

    public async Task<ApiClient> UpdateAsync(Guid id, ClientInput input, IfMatch ifMatch, CancellationToken cancellationToken)
    {
        var (client, me) = await LoadAsync(id, ifMatch, cancellationToken);
        if (input.OwnerUserId != client.OwnerUserId)
            await RequireOwnerAsync(input.OwnerUserId, cancellationToken);
        await RequireFreeNameAsync(input.Name, id, cancellationToken);

        client.Update(input.Name, input.Description, input.OwnerUserId, input.ContactEmail, clock);
        audit.Record(AdminAuditAction.ClientUpdated, Entity, id.ToString(), id, me,
            new { client.Name, client.Description, client.OwnerUserId, client.ContactEmail });
        await store.SaveChangesAsync(cancellationToken);
        return client;
    }

    public async Task<ApiClient> SetActiveAsync(Guid id, bool active, IfMatch? ifMatch, CancellationToken cancellationToken)
    {
        var (client, me) = await LoadAsync(id, ifMatch, cancellationToken);
        var changed = active ? client.Reactivate(clock) : client.Deactivate(clock);
        if (changed)
        {
            audit.Record(active ? AdminAuditAction.ClientReactivated : AdminAuditAction.ClientDeactivated, Entity, id.ToString(), id, me, new { });
            await store.SaveChangesAsync(cancellationToken);
        }

        return client;
    }

    public async Task<ApiClient> SetScopesAsync(Guid id, IReadOnlyCollection<string> scopeNames, IfMatch ifMatch, CancellationToken cancellationToken)
    {
        var (client, me) = await LoadAsync(id, ifMatch, cancellationToken);
        var catalog = await store.ScopesAsync(cancellationToken);
        var unknown = scopeNames.Where(n => catalog.All(s => s.Name != n)).ToList();
        if (unknown.Count > 0)
            throw new DomainValidationException("scope.unknown", $"Unknown scope(s): {string.Join(", ", unknown)}.");

        var wanted = catalog.Where(s => scopeNames.Contains(s.Name)).ToList();
        var (added, removed) = client.SetScopes(wanted, me, clock);
        if (added.Count > 0 || removed.Count > 0)
        {
            string NameOf(int scopeId) => catalog.Single(s => s.Id == scopeId).Name;
            audit.Record(AdminAuditAction.ScopesChanged, Entity, id.ToString(), id, me,
                new { added = added.Select(NameOf), removed = removed.Select(NameOf) });
            await store.SaveChangesAsync(cancellationToken);
        }

        return client;
    }

    public async Task<ApiClient> ChangePlanAsync(Guid id, int planId, IfMatch ifMatch, CancellationToken cancellationToken)
    {
        var (client, me) = await LoadAsync(id, ifMatch, cancellationToken);
        var plan = await RequirePlanAsync(planId, cancellationToken);
        var from = client.ActiveSubscription?.SubscriptionPlanId;

        client.ChangePlan(plan, clock);
        audit.Record(AdminAuditAction.PlanChanged, Entity, id.ToString(), id, me, new { fromPlanId = from, to = plan.Code });
        await store.SaveChangesAsync(cancellationToken);
        return client;
    }

    private async Task<(ApiClient Client, Guid Me)> LoadAsync(Guid id, IfMatch? ifMatch, CancellationToken cancellationToken)
    {
        var me = await currentUser.GetUserIdAsync(cancellationToken);
        var client = await store.FindClientAsync(id, cancellationToken) ?? throw ClientNotFound(id);
        store.EnsureVersion(client, ifMatch);
        return (client, me);
    }

    private async Task RequireOwnerAsync(Guid ownerUserId, CancellationToken cancellationToken)
    {
        if (!(await directory.GetDisplayNamesAsync([ownerUserId], cancellationToken)).ContainsKey(ownerUserId))
            throw new DomainValidationException("client.owner_unknown", "The owner must be an existing ForgeSuite user.");
    }

    private async Task RequireFreeNameAsync(string name, Guid? exceptId, CancellationToken cancellationToken)
    {
        if (await store.ClientNameTakenAsync((name ?? string.Empty).Trim(), exceptId, cancellationToken))
            throw new DomainRuleViolationException("client.name_taken", $"Another client is already called '{name?.Trim()}'.");
    }

    private async Task<SubscriptionPlan> RequirePlanAsync(int planId, CancellationToken cancellationToken) =>
        await store.FindPlanAsync(planId, cancellationToken)
        ?? throw new DomainValidationException("plan.unknown", $"There is no plan {planId}.");

    internal static DomainNotFoundException ClientNotFound(Guid id) => new("client.not_found", $"API client {id} doesn't exist.");
}

/// <summary>Issued key: the credential, and the plaintext that exists only in this one response.</summary>
public sealed record IssuedKey(ApiCredential Credential, string Plaintext);

/// <summary>
/// The key lifecycle (ADR-006): issue (plaintext once), revoke, rotate with a grace period. Admins only; audited with
/// the key's id and hint, never its secret.
/// </summary>
public sealed class KeyAdministration(IDevGateStore store, AuditTrail audit, ICurrentUser currentUser, IOptions<DevGateOptions> options,
    TimeProvider clock)
{
    private const string Entity = nameof(ApiCredential);
    private DevGateOptions Settings => options.Value;

    public async Task<IssuedKey> IssueAsync(Guid clientId, DateTimeOffset? expiresAtUtc, CancellationToken cancellationToken)
    {
        var (client, me) = await ActiveClientAsync(clientId, cancellationToken);
        var issued = NewKey(client.Id, expiresAtUtc, me);
        audit.Record(AdminAuditAction.KeyIssued, Entity, issued.Credential.Id.ToString(), client.Id, me,
            new { issued.Credential.KeyId, issued.Credential.Hint, issued.Credential.ExpiresAtUtc });
        await store.SaveChangesAsync(cancellationToken);
        return issued;
    }

    public async Task<ApiCredential> RevokeAsync(Guid clientId, string keyId, string? reason, CancellationToken cancellationToken)
    {
        var me = await currentUser.GetUserIdAsync(cancellationToken);
        var key = await RequireKeyAsync(clientId, keyId, cancellationToken);
        key.Revoke(me, reason, clock.GetUtcNow());
        audit.Record(AdminAuditAction.KeyRevoked, Entity, key.Id.ToString(), clientId, me, new { key.KeyId, key.Hint, reason = key.RevokeReason });
        await store.SaveChangesAsync(cancellationToken);
        return key;
    }

    /// <summary>A new key replaces <paramref name="keyId"/>, which keeps working for the grace period (decision 3a).</summary>
    public async Task<IssuedKey> RotateAsync(Guid clientId, string keyId, int? graceHours, DateTimeOffset? expiresAtUtc,
        CancellationToken cancellationToken)
    {
        var grace = graceHours ?? Settings.DefaultRotationGraceHours;
        if (grace < 0 || grace > Settings.MaxRotationGraceHours)
            throw new DomainValidationException("key.grace_invalid", $"The grace period must be 0–{Settings.MaxRotationGraceHours} hours.");

        var (client, me) = await ActiveClientAsync(clientId, cancellationToken);
        var old = await RequireKeyAsync(clientId, keyId, cancellationToken);
        var issued = NewKey(client.Id, expiresAtUtc, me);
        old.RotateTo(issued.Credential, TimeSpan.FromHours(grace), clock.GetUtcNow());
        audit.Record(AdminAuditAction.KeyRotated, Entity, old.Id.ToString(), client.Id, me,
            new { from = old.KeyId, to = issued.Credential.KeyId, toHint = issued.Credential.Hint, oldKeyWorksUntil = old.ExpiresAtUtc });
        await store.SaveChangesAsync(cancellationToken);
        return issued;
    }

    private IssuedKey NewKey(Guid clientId, DateTimeOffset? expiresAtUtc, Guid me)
    {
        var now = clock.GetUtcNow();
        var expires = expiresAtUtc ?? now.AddDays(Settings.DefaultKeyLifetimeDays);
        if (expires > now.AddDays(Settings.MaxKeyLifetimeDays))
            throw new DomainValidationException("key.expiry_invalid", $"A key can be valid for at most {Settings.MaxKeyLifetimeDays} days.");

        var generated = ApiKeyFormat.Generate(Settings.Pepper);
        var credential = ApiCredential.Issue(clientId, generated, expires, me, now);
        store.Add(credential);
        return new IssuedKey(credential, generated.Plaintext);
    }

    private async Task<(ApiClient Client, Guid Me)> ActiveClientAsync(Guid clientId, CancellationToken cancellationToken)
    {
        var me = await currentUser.GetUserIdAsync(cancellationToken);
        var client = await store.FindClientAsync(clientId, cancellationToken) ?? throw ClientAdministration.ClientNotFound(clientId);
        if (!client.IsActive)
            throw new DomainRuleViolationException("client.inactive", "This client is deactivated. Reactivate it before issuing keys.");
        return (client, me);
    }

    private async Task<ApiCredential> RequireKeyAsync(Guid clientId, string keyId, CancellationToken cancellationToken) =>
        await store.FindKeyAsync(clientId, keyId, cancellationToken)
        ?? throw new DomainNotFoundException("key.not_found", $"Client {clientId} has no key {keyId}.");
}
