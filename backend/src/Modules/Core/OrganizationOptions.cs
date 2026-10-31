namespace ForgeSuite.Modules.Core;

/// <summary>Settings from the "Organization" configuration section.</summary>
public sealed class OrganizationOptions
{
    public const string SectionName = "Organization";

    /// <summary>
    /// How long a re-parenting waits for another one to finish (ISSUE-024) before answering 409 org.change_in_progress.
    /// Organisation edits are rare and quick, so a few seconds is plenty.
    /// </summary>
    public TimeSpan StructureLockTimeout { get; set; } = TimeSpan.FromSeconds(5);
}
