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
