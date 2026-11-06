using ForgeSuite.BuildingBlocks.Identity;

namespace ForgeSuite.Modules.DevGate.Domain;

// Reference data (DB design M13–M15): seeded with fixed ids in the migration, read-only through the API for now.

/// <summary>A permission an external client can be granted, e.g. <c>stock.read</c>.</summary>
public sealed class ApiScope
{
    // The names live in BuildingBlocks so endpoints in other modules can ask for them ([RequireScope], ADR-018).
    public const string StockRead = ExternalScopes.StockRead;
    public const string StockReserve = ExternalScopes.StockReserve;
    public const string RequestsRead = ExternalScopes.RequestsRead;
    public const string IncidentsCreate = ExternalScopes.IncidentsCreate;
    public const string UsageRead = ExternalScopes.UsageRead;

    private ApiScope()
    {
        Name = string.Empty;
        Description = string.Empty;
    }

    internal ApiScope(int id, string name, string description, bool isActive = true)
    {
        Id = id;
        Name = name;
        Description = description;
        IsActive = isActive;
    }

    public int Id { get; private set; }
    public string Name { get; private set; }
    public string Description { get; private set; }
    public bool IsActive { get; private set; }

    internal static IReadOnlyList<ApiScope> Seed { get; } =
    [
        new(1, StockRead, "Read stock balances"),
        new(2, StockReserve, "Reserve and release stock"),
        new(3, RequestsRead, "Read business requests"),
        new(4, IncidentsCreate, "Report incidents"),
        new(5, UsageRead, "Read this client's own usage"),
    ];
}

public enum RateLimitAlgorithm
{
    FixedWindow,
    SlidingWindow,
    TokenBucket,
}

/// <summary>How many requests a client may make per window (enforced from P4-2, per API instance).</summary>
public sealed class RateLimitPolicy
{
    private RateLimitPolicy()
    {
        Code = string.Empty;
    }

    internal RateLimitPolicy(int id, string code, RateLimitAlgorithm algorithm, int permitLimit, int windowSeconds, bool isActive = true)
    {
        Id = id;
        Code = code;
        Algorithm = algorithm;
        PermitLimit = permitLimit;
        WindowSeconds = windowSeconds;
        IsActive = isActive;
    }

    public int Id { get; private set; }
    public string Code { get; private set; }
    public RateLimitAlgorithm Algorithm { get; private set; }
    public int PermitLimit { get; private set; }
    public int WindowSeconds { get; private set; }
    public bool IsActive { get; private set; }

    // DB design M14: Basic 60/min · Standard 600/min · Premium 3000/min.
    internal static IReadOnlyList<RateLimitPolicy> Seed { get; } =
    [
        new(1, "BASIC", RateLimitAlgorithm.FixedWindow, 60, 60),
        new(2, "STANDARD", RateLimitAlgorithm.SlidingWindow, 600, 60),
        new(3, "PREMIUM", RateLimitAlgorithm.TokenBucket, 3000, 60),
    ];
}

/// <summary>What a client signs up for: a rate limit and a monthly quota (reported, not enforced yet: Phase 4 decision 9a).</summary>
public sealed class SubscriptionPlan
{
    public const int FreeId = 1;

    private SubscriptionPlan()
    {
        Code = string.Empty;
        Name = string.Empty;
    }

    internal SubscriptionPlan(int id, string code, string name, int rateLimitPolicyId, long? monthlyQuota, bool isActive = true)
    {
        Id = id;
        Code = code;
        Name = name;
        RateLimitPolicyId = rateLimitPolicyId;
        MonthlyQuota = monthlyQuota;
        IsActive = isActive;
    }

    public int Id { get; private set; }
    public string Code { get; private set; }
    public string Name { get; private set; }
    public int RateLimitPolicyId { get; private set; }

    /// <summary>Requests per calendar month; null means unlimited.</summary>
    public long? MonthlyQuota { get; private set; }

    public bool IsActive { get; private set; }

    // DB design M15: Free → Basic · Standard → Standard · Enterprise → Premium.
    internal static IReadOnlyList<SubscriptionPlan> Seed { get; } =
    [
        new(FreeId, "FREE", "Free", 1, 10_000),
        new(2, "STANDARD", "Standard", 2, 1_000_000),
        new(3, "ENTERPRISE", "Enterprise", 3, null),
    ];
}
