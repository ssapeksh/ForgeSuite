using ForgeSuite.BuildingBlocks.Pagination;
using Microsoft.EntityFrameworkCore;

namespace ForgeSuite.BuildingBlocks.Persistence;

public static class QueryableExtensions
{
    /// <summary>Runs a count query and a page query. The caller must apply a stable ordering first.</summary>
    public static async Task<PagedResult<T>> ToPagedResultAsync<T>(
        this IQueryable<T> query, int page, int pageSize, CancellationToken cancellationToken)
    {
        var totalCount = await query.CountAsync(cancellationToken);
        var items = await query.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        return new PagedResult<T>(items, page, pageSize, totalCount);
    }
}
