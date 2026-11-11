using ForgeSuite.Contracts.Organization;

namespace ForgeSuite.Modules.FlowForge.Application;

/// <summary>
/// Names for the people and positions on requests (P6-1 decision 3a). FlowForge stores ids only; names and titles live
/// in Core and are read through the directory after the query, once per response for every id it mentions.
/// </summary>
public sealed class RequestNames(IOrganizationDirectory directory)
{
    /// <summary>Display names for the given user ids (nulls ignored); unknown ids give null.</summary>
    public async Task<Func<Guid?, string?>> PeopleAsync(IEnumerable<Guid?> userIds, CancellationToken cancellationToken)
    {
        var wanted = userIds.OfType<Guid>().ToHashSet();
        if (wanted.Count == 0)
            return _ => null;
        var names = await directory.GetDisplayNamesAsync(wanted, cancellationToken);
        return id => id is { } key && names.TryGetValue(key, out var name) ? name : null;
    }

    /// <summary>Titles for the given position ids; one small read per distinct position (a page mentions a handful).</summary>
    public async Task<Func<int, string?>> PositionsAsync(IEnumerable<int> positionIds, CancellationToken cancellationToken)
    {
        var titles = new Dictionary<int, string?>();
        foreach (var id in positionIds.Distinct())
            titles[id] = (await directory.GetPositionAsync(id, cancellationToken))?.Title;
        return id => titles.GetValueOrDefault(id);
    }
}
