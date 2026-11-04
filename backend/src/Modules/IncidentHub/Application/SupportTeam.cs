using ForgeSuite.Contracts.Organization;
using Microsoft.Extensions.Options;

namespace ForgeSuite.Modules.IncidentHub.Application;

public sealed class IncidentHubOptions
{
    public const string Section = "IncidentHub";

    /// <summary>The department whose members (and its sub-departments') can be assigned incidents (ADR-017 decision 3a).</summary>
    public string SupportDepartmentCode { get; set; } = "IT-SUP";
}

/// <summary>One person who can be assigned incidents, with every support position they hold.</summary>
/// <remarks>PositionIds and PositionTitles are parallel lists: the support positions this person holds.</remarks>
public sealed record SupportTeamMember(Guid UserId, string DisplayName, IReadOnlyList<int> PositionIds, IReadOnlyList<string> PositionTitles);

/// <summary>
/// Who can be assigned incidents (ADR-017 decision 3a). Roles live in the token, so the API can't tell whether someone
/// ELSE is a SupportAgent; the organisation can: Active holders of positions in the support department or below it.
/// </summary>
public sealed class SupportTeam(IOrganizationDirectory directory, IOptions<IncidentHubOptions> options)
{
    public async Task<IReadOnlyList<SupportTeamMember>> MembersAsync(CancellationToken cancellationToken)
    {
        var department = await directory.GetDepartmentByCodeAsync(options.Value.SupportDepartmentCode, cancellationToken);
        if (department is not { IsActive: true })
            return [];

        var members = await directory.GetActiveMembersAsync(department.DepartmentId, cancellationToken);
        return members.GroupBy(m => (m.UserId, m.DisplayName))
            .Select(g => new SupportTeamMember(g.Key.UserId, g.Key.DisplayName, g.Select(m => m.PositionId).ToList(),
                g.Select(m => m.PositionTitle).ToList()))
            .ToList();
    }
}
