namespace ForgeSuite.Modules.FlowForge;

/// <summary>Settings from the "FlowForge" configuration section.</summary>
public sealed class FlowForgeOptions
{
    public const string SectionName = "FlowForge";

    /// <summary>ISO 4217 code for request amounts. One company currency for now (scope decision 2026-10-19).</summary>
    public string Currency { get; set; } = "INR";
}
