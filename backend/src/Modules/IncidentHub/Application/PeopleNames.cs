using ForgeSuite.Contracts.Organization;

namespace ForgeSuite.Modules.IncidentHub.Application;

/// <summary>
/// Display names for the people on an incident (P3-3 decision 1a). IncidentHub stores user ids only; names live in Core
/// and are read through the directory, one call per response for every id it mentions.
/// </summary>
public sealed class PeopleNames(IOrganizationDirectory directory)
{
    /// <summary>A lookup for the given ids (nulls ignored); unknown ids give null.</summary>
    public async Task<Func<Guid?, string?>> ForAsync(IEnumerable<Guid?> ids, CancellationToken cancellationToken)
    {
        var wanted = ids.OfType<Guid>().ToHashSet();
        var names = await directory.GetDisplayNamesAsync(wanted, cancellationToken);
        return id => id is { } key && names.TryGetValue(key, out var name) ? name : null;
    }
}
