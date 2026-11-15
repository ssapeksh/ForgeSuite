using System.Text.RegularExpressions;
using ForgeSuite.BuildingBlocks.Domain;

namespace ForgeSuite.Modules.FlowForge.Domain;

/// <summary>
/// One version of an approval flow: an ordered list of steps (ADR-010). Versions are copy-on-write:
/// changing a flow adds version N+1 and leaves N untouched, so every request can say exactly which
/// definition routed it. Rules point at the <see cref="Key"/> and always use the current version.
/// </summary>
public sealed partial class ApprovalFlow : IAuditable
{
    /// <summary>The flow used when no rule matches. It always exists (seeded by the migration) and can't be deactivated.</summary>
    public const string DefaultKey = "default";

    public const int MaxKeyLength = 64;
    public const int MaxNameLength = 100;
    public const int MaxSteps = 10;

    private readonly List<ApprovalFlowStep> _steps = [];

    private ApprovalFlow()
    {
        Key = string.Empty;
        Name = string.Empty;
    }

    /// <summary>Version 1 of a new flow.</summary>
    public ApprovalFlow(string key, string name, IReadOnlyList<ApprovalStepDefinition> steps, TimeProvider clock)
        : this(NormalizeKey(key), name, version: 1, steps, clock)
    {
    }

    private ApprovalFlow(string key, string name, int version, IReadOnlyList<ApprovalStepDefinition> steps, TimeProvider clock)
    {
        if (steps.Count == 0)
            throw new DomainValidationException("flow.no_steps", "A flow needs at least one step.");
        if (steps.Count > MaxSteps)
            throw new DomainValidationException("flow.too_many_steps", $"A flow can have at most {MaxSteps} steps.");

        Key = key;
        Name = name.Trim();
        Version = version;
        IsCurrent = true;
        IsActive = true;
        CreatedAtUtc = clock.GetUtcNow();
        _steps.AddRange(steps.Select((step, i) => new ApprovalFlowStep(i + 1, step)));
    }

    public int Id { get; private set; }

    /// <summary>Stable lower-case identifier shared by all versions, e.g. "large-purchase".</summary>
    public string Key { get; private set; }

    public string Name { get; private set; }
    public int Version { get; private set; }

    /// <summary>True for the latest version of the key; older versions are kept for the record.</summary>
    public bool IsCurrent { get; private set; }

    /// <summary>Whether the flow can be used. Only meaningful on the current version.</summary>
    public bool IsActive { get; private set; }

    public DateTimeOffset CreatedAtUtc { get; private set; }

    /// <summary>
    /// Who saved this version (each edit is a new version, so this is the version's author) and who changed the row last
    /// (deactivated, reactivated, or replaced it): filled when it's saved (IAuditable, P6-5a).
    /// </summary>
    public Guid CreatedBy { get; private set; }

    public Guid UpdatedBy { get; private set; }

    public IReadOnlyList<ApprovalFlowStep> Steps => _steps;

    public bool IsDefault => Key == DefaultKey;

    /// <summary>Replaces the name and steps by adding the next version; this version stops being current.</summary>
    public ApprovalFlow CreateNextVersion(string name, IReadOnlyList<ApprovalStepDefinition> steps, TimeProvider clock)
    {
        if (!IsCurrent)
            throw new DomainRuleViolationException("flow.not_current", $"Version {Version} of '{Key}' has been replaced; change the current version.");
        if (!IsActive)
            throw new DomainRuleViolationException("flow.inactive", $"Flow '{Key}' is deactivated and can't be changed.");

        var next = new ApprovalFlow(Key, name, Version + 1, steps, clock);
        IsCurrent = false;
        return next;
    }

    public void Deactivate(bool usedByActiveRules)
    {
        if (IsDefault)
            throw new DomainRuleViolationException("flow.default_required", "The default flow is used when no rule matches; it can't be deactivated.");
        if (usedByActiveRules)
            throw new DomainRuleViolationException("flow.in_use", $"Active rules still route to '{Key}'; deactivate or re-point them first.");

        IsActive = false;
    }

    /// <summary>Back in use (P6-5a). Only the current version: older versions are history.</summary>
    public void Reactivate()
    {
        if (!IsCurrent)
            throw new DomainRuleViolationException("flow.not_current", $"Version {Version} of '{Key}' has been replaced; reactivate the current version.");
        IsActive = true;
    }

    /// <summary>Lower-case letters, digits and hyphens, so keys are safe in URLs and easy to type.</summary>
    public static string NormalizeKey(string key)
    {
        var normalized = key.Trim().ToLowerInvariant();
        if (normalized.Length is < 2 or > MaxKeyLength || !KeyPattern().IsMatch(normalized))
            throw new DomainValidationException("flow.key_invalid",
                $"A flow key is 2 to {MaxKeyLength} characters: lower-case letters, digits and hyphens, starting with a letter or digit.");
        return normalized;
    }

    [GeneratedRegex("^[a-z0-9][a-z0-9-]*$")]
    private static partial Regex KeyPattern();
}

/// <summary>
/// One step of a flow version. The rule is stored as a kind plus that kind's single parameter
/// (a check constraint in the database keeps the columns consistent).
/// </summary>
public sealed class ApprovalFlowStep
{
    public const int MaxNameLength = 200;

    private ApprovalFlowStep()
    {
        Name = string.Empty;
    }

    internal ApprovalFlowStep(int stepNumber, ApprovalStepDefinition definition)
    {
        var name = definition.Name?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > MaxNameLength)
            throw new DomainValidationException("flow.step_name_invalid", $"Step {stepNumber} needs a name of at most {MaxNameLength} characters.");

        StepNumber = stepNumber;
        Name = name;
        Kind = definition.Rule.Kind;
        switch (definition.Rule)
        {
            case ReportingLineRule { LevelsUp: >= 1 and <= ReportingLineRule.MaxLevelsUp } rule:
                LevelsUp = rule.LevelsUp;
                break;
            case UpToRankRule { MinRank: >= 0 } rule:
                MinRank = rule.MinRank;
                break;
            case FixedPositionRule { PositionId: > 0 } rule:
                PositionId = rule.PositionId;
                break;
            default:
                throw new DomainValidationException("flow.step_parameters", $"Step {stepNumber} ('{name}'): {Describe(definition.Rule)}");
        }
    }

    public int Id { get; private set; }
    public int ApprovalFlowId { get; private set; }
    public int StepNumber { get; private set; }
    public string Name { get; private set; }
    public ApproverKind Kind { get; private set; }
    public int? LevelsUp { get; private set; }
    public int? MinRank { get; private set; }
    public int? PositionId { get; private set; }

    public ApproverRule Rule => Kind switch
    {
        ApproverKind.ReportingLine => new ReportingLineRule(LevelsUp!.Value),
        ApproverKind.UpToRank => new UpToRankRule(MinRank!.Value),
        ApproverKind.FixedPosition => new FixedPositionRule(PositionId!.Value),
        _ => throw new InvalidOperationException($"Unknown approver kind {Kind}.")
    };

    private static string Describe(ApproverRule rule) => rule switch
    {
        ReportingLineRule => $"levelsUp must be between 1 and {ReportingLineRule.MaxLevelsUp}.",
        UpToRankRule => "minRank can't be negative.",
        FixedPositionRule => "positionId must be a position id.",
        _ => $"unknown approver kind {rule.GetType().Name}."
    };
}
