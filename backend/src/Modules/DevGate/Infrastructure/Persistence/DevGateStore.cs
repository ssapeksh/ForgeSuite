using ForgeSuite.BuildingBlocks.Concurrency;
using ForgeSuite.BuildingBlocks.Persistence;
using ForgeSuite.Modules.DevGate.Application;
using ForgeSuite.Modules.DevGate.Domain;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace ForgeSuite.Modules.DevGate.Infrastructure.Persistence;

internal sealed class DevGateStore(DevGateDbContext db) : IDevGateStore
{
    public Task<ApiClient?> FindClientAsync(Guid id, CancellationToken cancellationToken) =>
        db.ApiClients.Include(x => x.Scopes).Include(x => x.Subscriptions).SingleOrDefaultAsync(x => x.Id == id, cancellationToken);

    public Task<bool> ClientNameTakenAsync(string name, Guid? exceptId, CancellationToken cancellationToken) =>
        db.ApiClients.AnyAsync(x => x.Name == name && x.Id != exceptId, cancellationToken);

    public async Task<IReadOnlyList<ApiScope>> ScopesAsync(CancellationToken cancellationToken) =>
        await db.ApiScopes.AsNoTracking().OrderBy(x => x.Id).ToListAsync(cancellationToken);

    public Task<SubscriptionPlan?> FindPlanAsync(int id, CancellationToken cancellationToken) =>
        db.SubscriptionPlans.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, cancellationToken);

    public Task<ApiCredential?> FindKeyAsync(Guid clientId, string keyId, CancellationToken cancellationToken) =>
        db.ApiCredentials.SingleOrDefaultAsync(x => x.ApiClientId == clientId && x.KeyId == keyId, cancellationToken);

    public void EnsureVersion(ApiClient client, IfMatch? ifMatch) => db.EnsureMatches(client, ifMatch, "client");

    public void Add(ApiClient client) => db.ApiClients.Add(client);

    public void Add(ApiCredential credential) => db.ApiCredentials.Add(credential);

    public void Add(AdminAuditRecord record) => db.AdminAuditRecords.Add(record);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}

/// <summary>The request's correlation id is its TraceIdentifier (set by CorrelationIdMiddleware from X-Correlation-ID).</summary>
internal sealed class HttpCorrelationId(IHttpContextAccessor accessor) : ICorrelationId
{
    public string? Current => accessor.HttpContext?.TraceIdentifier;
}
