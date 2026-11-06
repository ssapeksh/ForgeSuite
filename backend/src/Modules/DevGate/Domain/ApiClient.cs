using ForgeSuite.BuildingBlocks.Domain;

namespace ForgeSuite.Modules.DevGate.Domain;

/// <summary>
/// An external application allowed to call ForgeSuite's external API (DB design §7). Managed by admins only (Phase 4
/// decision 2a); its owner is a ForgeSuite user, the contact. Deactivated, never deleted: its keys and usage stay.
/// </summary>
public sealed class ApiClient : IAuditable
{
    public const int NameMinLength = 3;
    public const int NameMaxLength = 100;
    public const int DescriptionMaxLength = 500;
    public const int EmailMaxLength = 256;

    private readonly List<ApiClientScope> _scopes = [];
    private readonly List<ApiClientSubscription> _subscriptions = [];

    private ApiClient()
    {
        Name = string.Empty;
        ContactEmail = string.Empty;
    }

    public Guid Id { get; private set; }
    public string Name { get; private set; }
    public string? Description { get; private set; }
    public Guid OwnerUserId { get; private set; }
    public string ContactEmail { get; private set; }
    public bool IsActive { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public Guid CreatedBy { get; private set; }
    public Guid UpdatedBy { get; private set; }

    public IReadOnlyList<ApiClientScope> Scopes => _scopes;

    /// <summary>Every plan the client has had; exactly one is active.</summary>
    public IReadOnlyList<ApiClientSubscription> Subscriptions => _subscriptions;

    public ApiClientSubscription? ActiveSubscription => _subscriptions.SingleOrDefault(s => s.IsActive);

    public static ApiClient Register(string name, string? description, Guid ownerUserId, string contactEmail, SubscriptionPlan plan,
        TimeProvider clock)
    {
        var now = clock.GetUtcNow();
        var client = new ApiClient { Id = Guid.NewGuid(), IsActive = true, CreatedAtUtc = now };
        client.Set(name, description, ownerUserId, contactEmail, now);
        client._subscriptions.Add(ApiClientSubscription.Start(client.Id, plan, now));
        return client;
    }

    public void Update(string name, string? description, Guid ownerUserId, string contactEmail, TimeProvider clock) =>
        Set(name, description, ownerUserId, contactEmail, clock.GetUtcNow());

    /// <summary>Its keys stop working (checked when a key is used, P4-2); nothing is deleted. Already inactive: no change.</summary>
    public bool Deactivate(TimeProvider clock) => SetActive(false, clock);

    public bool Reactivate(TimeProvider clock) => SetActive(true, clock);

    /// <summary>
    /// Replaces the granted scopes with <paramref name="scopes"/>. Returns the scope ids added and removed (for the audit);
    /// nothing changed: both empty. Retired scopes can't be granted, but stay if already held and not removed.
    /// </summary>
    public (IReadOnlyList<int> Added, IReadOnlyList<int> Removed) SetScopes(IReadOnlyCollection<ApiScope> scopes, Guid actorId,
        TimeProvider clock)
    {
        var wanted = scopes.Select(s => s.Id).ToHashSet();
        var current = _scopes.Select(s => s.ApiScopeId).ToHashSet();
        var newOnes = scopes.Where(s => !current.Contains(s.Id)).ToList();
        if (newOnes.FirstOrDefault(s => !s.IsActive) is { } retired)
            throw new DomainRuleViolationException("scope.inactive", $"Scope '{retired.Name}' is no longer in use.");

        var removed = _scopes.Where(s => !wanted.Contains(s.ApiScopeId)).ToList();
        var now = clock.GetUtcNow();
        foreach (var gone in removed)
            _scopes.Remove(gone);
        foreach (var scope in newOnes)
            _scopes.Add(new ApiClientScope(Id, scope.Id, actorId, now));
        if (removed.Count > 0 || newOnes.Count > 0)
            UpdatedAtUtc = now;

        return (newOnes.Select(s => s.Id).ToList(), removed.Select(s => s.ApiScopeId).ToList());
    }

    /// <summary>Ends the current plan now and starts <paramref name="plan"/>. The same plan again: 409.</summary>
    public void ChangePlan(SubscriptionPlan plan, TimeProvider clock)
    {
        if (!plan.IsActive)
            throw new DomainRuleViolationException("plan.inactive", $"Plan '{plan.Name}' is no longer offered.");
        var current = ActiveSubscription;
        if (current?.SubscriptionPlanId == plan.Id)
            throw new DomainRuleViolationException("client.plan_unchanged", $"The client is already on the {plan.Name} plan.");

        var now = clock.GetUtcNow();
        current?.End(now);
        _subscriptions.Add(ApiClientSubscription.Start(Id, plan, now));
        UpdatedAtUtc = now;
    }

    private bool SetActive(bool active, TimeProvider clock)
    {
        if (IsActive == active)
            return false;
        IsActive = active;
        UpdatedAtUtc = clock.GetUtcNow();
        return true;
    }

    private void Set(string name, string? description, Guid ownerUserId, string contactEmail, DateTimeOffset now)
    {
        var trimmed = (name ?? string.Empty).Trim();
        if (trimmed.Length < NameMinLength || trimmed.Length > NameMaxLength)
            throw new DomainValidationException("client.name_invalid", $"The name must be {NameMinLength}–{NameMaxLength} characters.");
        var text = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        if (text?.Length > DescriptionMaxLength)
            throw new DomainValidationException("client.description_invalid", $"Keep the description to {DescriptionMaxLength} characters.");
        var email = (contactEmail ?? string.Empty).Trim();
        if (email.Length is 0 or > EmailMaxLength || !email.Contains('@'))
            throw new DomainValidationException("client.email_invalid", "Give a contact email address.");
        if (ownerUserId == Guid.Empty)
            throw new DomainValidationException("client.owner_required", "Choose the ForgeSuite user who owns this client.");

        (Name, Description, OwnerUserId, ContactEmail, UpdatedAtUtc) = (trimmed, text, ownerUserId, email, now);
    }
}

/// <summary>A scope granted to a client, with who granted it and when.</summary>
public sealed class ApiClientScope
{
    private ApiClientScope()
    {
    }

    internal ApiClientScope(Guid apiClientId, int apiScopeId, Guid grantedBy, DateTimeOffset grantedAtUtc)
    {
        ApiClientId = apiClientId;
        ApiScopeId = apiScopeId;
        GrantedBy = grantedBy;
        GrantedAtUtc = grantedAtUtc;
    }

    public Guid ApiClientId { get; private set; }
    public int ApiScopeId { get; private set; }
    public Guid GrantedBy { get; private set; }
    public DateTimeOffset GrantedAtUtc { get; private set; }
}

/// <summary>One plan over a period. Exactly one subscription per client is active (a filtered unique index).</summary>
public sealed class ApiClientSubscription
{
    private ApiClientSubscription()
    {
    }

    public Guid Id { get; private set; }
    public Guid ApiClientId { get; private set; }
    public int SubscriptionPlanId { get; private set; }
    public DateTimeOffset StartsAtUtc { get; private set; }
    public DateTimeOffset? EndsAtUtc { get; private set; }
    public bool IsActive { get; private set; }

    internal static ApiClientSubscription Start(Guid clientId, SubscriptionPlan plan, DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(),
        ApiClientId = clientId,
        SubscriptionPlanId = plan.Id,
        StartsAtUtc = now,
        IsActive = true,
    };

    internal void End(DateTimeOffset now)
    {
        IsActive = false;
        EndsAtUtc = now;
    }
}
