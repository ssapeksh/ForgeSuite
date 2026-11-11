using System.ComponentModel.DataAnnotations;
using ForgeSuite.Modules.DevGate.Domain;

namespace ForgeSuite.Modules.DevGate.Api.Contracts;

// Validation attributes sit on the record parameters (ISSUE-001); the domain checks the same rules again.

public sealed record CreateClientDto(
    [Required, StringLength(ApiClient.NameMaxLength, MinimumLength = ApiClient.NameMinLength)] string Name,
    [StringLength(ApiClient.DescriptionMaxLength)] string? Description,
    [Required] Guid? OwnerUserId,
    [Required, EmailAddress, StringLength(ApiClient.EmailMaxLength)] string ContactEmail,
    int? PlanId);

public sealed record UpdateClientDto(
    [Required, StringLength(ApiClient.NameMaxLength, MinimumLength = ApiClient.NameMinLength)] string Name,
    [StringLength(ApiClient.DescriptionMaxLength)] string? Description,
    [Required] Guid? OwnerUserId,
    [Required, EmailAddress, StringLength(ApiClient.EmailMaxLength)] string ContactEmail);

/// <summary>The complete set of scopes the client should have; anything not listed is removed.</summary>
public sealed record SetClientScopesDto([Required] IReadOnlyList<string> Scopes);

public sealed record ChangeClientPlanDto([Range(1, int.MaxValue)] int PlanId);

public sealed record ClientDto(
    Guid Id, string Name, string? Description, Guid OwnerUserId, string? OwnerName, string ContactEmail, bool IsActive,
    IReadOnlyList<string> Scopes, int? PlanId, string? PlanCode, DateTimeOffset CreatedAtUtc, DateTimeOffset UpdatedAtUtc, string ETag);

/// <summary>Defaults: 365 days; at most 730 (Phase 4 decision 4a).</summary>
public sealed record IssueKeyDto(DateTimeOffset? ExpiresAtUtc);

/// <summary>The old key keeps working for <c>graceHours</c> (default 24, at most 168), then stops.</summary>
public sealed record RotateKeyDto(int? GraceHours, DateTimeOffset? ExpiresAtUtc);

public sealed record RevokeKeyDto([StringLength(ApiCredential.RevokeReasonMaxLength)] string? Reason);

/// <summary>A key as shown after issue: its id and hint, never the secret.</summary>
public sealed record ApiKeyDto(
    string KeyId, string Display, CredentialStatus Status, DateTimeOffset CreatedAtUtc, Guid CreatedBy, DateTimeOffset? ExpiresAtUtc,
    DateTimeOffset? RevokedAtUtc, string? RevokeReason, string? ReplacedByKeyId, DateTimeOffset? LastUsedAtUtc);

/// <summary>
/// The only response that ever contains a key's plaintext (<c>apiKey</c>). Store it now: it can't be shown again,
/// only revoked or rotated. Sent with Cache-Control: no-store.
/// </summary>
public sealed record IssuedKeyDto(ApiKeyDto Key, string ApiKey, string Warning);

public sealed record AdminAuditRecordDto(
    AdminAuditAction Action, string EntityType, string EntityId, Guid ActorId, string Details, string? CorrelationId, DateTimeOffset OccurredAtUtc);

public sealed record ApiScopeDto(int Id, string Name, string Description, bool IsActive);

public sealed record SubscriptionPlanDto(
    int Id, string Code, string Name, long? MonthlyQuota, RateLimitAlgorithm Algorithm, int PermitLimit, int WindowSeconds, bool IsActive);

// ---------- external API (/external/v1, ADR-018): what a key's holder sees ----------

public sealed record ExternalRateLimitDto(RateLimitAlgorithm Algorithm, int PermitLimit, int WindowSeconds);

/// <summary>The client behind the key, the key as it is displayed (id and hint, never the secret), its scopes and its limit.</summary>
public sealed record ExternalWhoAmIDto(
    Guid ClientId, string ClientName, string Key, DateTimeOffset? KeyExpiresAtUtc, IReadOnlyList<string> Scopes, string Plan,
    ExternalRateLimitDto RateLimit);

// ---------- usage (P4-3): for admins (any client) and for a client itself (usage.read) ----------

/// <summary>
/// One UTC day of a client's calls. Succeeded: status below 400. ClientErrors: 4xx except 429. RateLimited: 429 (counts
/// 0 units). Days without calls are listed with zeros.
/// </summary>
public sealed record UsageDayDto(
    DateOnly Date, int Requests, int Units, int Succeeded, int ClientErrors, int RateLimited, int ServerErrors, int AverageDurationMs,
    int MaxDurationMs);

public sealed record UsageRouteDto(string HttpMethod, string RouteTemplate, int Requests, int AverageDurationMs);

/// <summary>The quota period so far: the calendar month in UTC. Over the quota is reported, not refused (Phase 4 decision 9a).</summary>
public sealed record UsageMonthDto(DateOnly MonthStart, long Units, long? MonthlyQuota, decimal? PercentUsed);

/// <summary>An admin's view of one client's usage between FromUtc (inclusive) and ToUtc (exclusive), at most 90 days.</summary>
public sealed record ClientUsageDto(
    Guid ClientId, string Plan, DateTimeOffset FromUtc, DateTimeOffset ToUtc, IReadOnlyList<UsageDayDto> Days, IReadOnlyList<UsageRouteDto> TopRoutes,
    UsageMonthDto MonthToDate);

/// <summary>What a key's holder sees about its own client: this month against the quota, and the last 30 days.</summary>
public sealed record ExternalUsageDto(string Plan, UsageMonthDto MonthToDate, IReadOnlyList<UsageDayDto> Days);

// ---------- usage across all clients (P6-3, ISSUE-080): the admin Dashboard ----------

/// <summary>
/// This UTC month so far, across every client: the totals, and one row per client (idle ones with zeros), the highest
/// share of quota first and unlimited plans last.
/// </summary>
public sealed record UsageSummaryDto(DateOnly MonthStart, DateTimeOffset AsOfUtc, UsageTotalsDto Totals, IReadOnlyList<ClientMonthUsageDto> Clients);

/// <summary>Every client's calls this month, counted the same way as <see cref="UsageDayDto"/>.</summary>
public sealed record UsageTotalsDto(long Requests, long Units, long Succeeded, long ClientErrors, long RateLimited, long ServerErrors);

/// <summary>One client's month so far against its plan's quota; PercentUsed is null for an unlimited plan.</summary>
public sealed record ClientMonthUsageDto(
    Guid ClientId, string Name, bool IsActive, string? Plan, long Requests, long Units, long? MonthlyQuota, decimal? PercentUsed);
