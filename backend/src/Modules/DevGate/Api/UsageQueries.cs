using ForgeSuite.BuildingBlocks.Domain;
using ForgeSuite.Modules.DevGate.Api.Contracts;
using ForgeSuite.Modules.DevGate.Domain;
using ForgeSuite.Modules.DevGate.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ForgeSuite.Modules.DevGate.Api;

/// <summary>
/// Usage reports, grouped in SQL over the raw records (P4-3 decision 6a): the (ApiClientId, OccurredAtUtc) index covers
/// one client's 90 days. Shared by the admin report and the client's own.
/// </summary>
public sealed class UsageQueries(DevGateDbContext db)
{
    public const int DefaultDays = 30;
    public const int MaxDays = 90;
    public const int TopRouteCount = 10;

    /// <summary>The range to report on: defaults to the last <see cref="DefaultDays"/> days; 400 usage.range_invalid when backwards or longer than <see cref="MaxDays"/>.</summary>
    public static (DateTimeOffset From, DateTimeOffset To) Range(DateTimeOffset? fromUtc, DateTimeOffset? toUtc, DateTimeOffset now)
    {
        var to = toUtc ?? now;
        var from = fromUtc ?? to.AddDays(-DefaultDays);
        if (from >= to || to - from > TimeSpan.FromDays(MaxDays))
            throw new DomainValidationException("usage.range_invalid", $"fromUtc must be before toUtc, and the range at most {MaxDays} days.");
        return (from, to);
    }

    public async Task<IReadOnlyList<UsageDayDto>> DaysAsync(Guid clientId, DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken)
    {
        var found = await InRange(clientId, from, to)
            .GroupBy(x => x.OccurredAtUtc.Date)
            .Select(g => new
            {
                Day = g.Key,
                Requests = g.Count(),
                Units = g.Sum(x => x.Units),
                Succeeded = g.Count(x => x.StatusCode < 400),
                ClientErrors = g.Count(x => x.StatusCode >= 400 && x.StatusCode < 500 && x.StatusCode != 429),
                RateLimited = g.Count(x => x.StatusCode == 429),
                ServerErrors = g.Count(x => x.StatusCode >= 500),
                AverageDuration = g.Average(x => (double)x.DurationMs),
                MaxDuration = g.Max(x => x.DurationMs),
            })
            .ToListAsync(cancellationToken);

        var days = found.Select(d => new UsageDayDto(DateOnly.FromDateTime(d.Day), d.Requests, d.Units, d.Succeeded, d.ClientErrors, d.RateLimited,
            d.ServerErrors, (int)Math.Round(d.AverageDuration), d.MaxDuration));
        return FillDays(DateOnly.FromDateTime(from.UtcDateTime), DateOnly.FromDateTime(to.UtcDateTime.AddTicks(-1)), days);
    }

    public async Task<IReadOnlyList<UsageRouteDto>> TopRoutesAsync(Guid clientId, DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken) =>
        (await InRange(clientId, from, to)
            .GroupBy(x => new { x.HttpMethod, x.RouteTemplate })
            .Select(g => new { g.Key.HttpMethod, g.Key.RouteTemplate, Requests = g.Count(), AverageDuration = g.Average(x => (double)x.DurationMs) })
            .OrderByDescending(x => x.Requests).ThenBy(x => x.RouteTemplate)
            .Take(TopRouteCount)
            .ToListAsync(cancellationToken))
        .Select(x => new UsageRouteDto(x.HttpMethod, x.RouteTemplate, x.Requests, (int)Math.Round(x.AverageDuration)))
        .ToList();

    /// <summary>The client's plan and this month's units against its quota (null when the client doesn't exist).</summary>
    public async Task<(string Plan, UsageMonthDto Month)?> MonthToDateAsync(Guid clientId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var plan = await (from subscription in db.ApiClientSubscriptions
                          where subscription.ApiClientId == clientId && subscription.IsActive
                          join p in db.SubscriptionPlans on subscription.SubscriptionPlanId equals p.Id
                          select new { p.Code, p.MonthlyQuota }).SingleOrDefaultAsync(cancellationToken);
        if (plan is null)
            return null;

        var monthStart = UsagePeriod.MonthStart(now);
        var units = await db.ApiUsageRecords.Where(x => x.ApiClientId == clientId && x.OccurredAtUtc >= monthStart)
            .SumAsync(x => (long)x.Units, cancellationToken);
        return (plan.Code, new UsageMonthDto(DateOnly.FromDateTime(monthStart.UtcDateTime), units, plan.MonthlyQuota,
            UsagePeriod.PercentUsed(units, plan.MonthlyQuota)));
    }

    /// <summary>
    /// This month across every client (P6-3, ISSUE-080). Two queries: the month's records grouped by client in SQL (the
    /// OccurredAtUtc index bounds the scan to this month), then the clients with their plans; a client without calls gets
    /// zeros instead of disappearing, which a plain GROUP BY over the records would do.
    /// </summary>
    public async Task<UsageSummaryDto> MonthSummaryAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var monthStart = UsagePeriod.MonthStart(now);
        var used = await db.ApiUsageRecords.AsNoTracking()
            .Where(x => x.OccurredAtUtc >= monthStart)
            .GroupBy(x => x.ApiClientId)
            .Select(g => new
            {
                ClientId = g.Key,
                Requests = g.LongCount(),
                Units = g.Sum(x => (long)x.Units),
                Succeeded = g.LongCount(x => x.StatusCode < 400),
                ClientErrors = g.LongCount(x => x.StatusCode >= 400 && x.StatusCode < 500 && x.StatusCode != 429),
                RateLimited = g.LongCount(x => x.StatusCode == 429),
                ServerErrors = g.LongCount(x => x.StatusCode >= 500),
            })
            .ToDictionaryAsync(x => x.ClientId, cancellationToken);

        var clients = await db.ApiClients.AsNoTracking()
            .Select(c => new
            {
                c.Id, c.Name, c.IsActive,
                Plan = c.Subscriptions.Where(s => s.IsActive)
                    .Join(db.SubscriptionPlans, s => s.SubscriptionPlanId, p => p.Id, (_, p) => new { p.Code, p.MonthlyQuota }).FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);

        var rows = clients
            .Select(c =>
            {
                var u = used.GetValueOrDefault(c.Id);
                var units = u?.Units ?? 0;
                return new ClientMonthUsageDto(c.Id, c.Name, c.IsActive, c.Plan?.Code, u?.Requests ?? 0, units, c.Plan?.MonthlyQuota,
                    UsagePeriod.PercentUsed(units, c.Plan?.MonthlyQuota));
            })
            .OrderBy(r => r.PercentUsed is null)
            .ThenByDescending(r => r.PercentUsed)
            .ThenByDescending(r => r.Units)
            .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var all = used.Values;
        var totals = new UsageTotalsDto(all.Sum(x => x.Requests), all.Sum(x => x.Units), all.Sum(x => x.Succeeded), all.Sum(x => x.ClientErrors),
            all.Sum(x => x.RateLimited), all.Sum(x => x.ServerErrors));
        return new UsageSummaryDto(DateOnly.FromDateTime(monthStart.UtcDateTime), now, totals, rows);
    }

    /// <summary>Every day from <paramref name="first"/> to <paramref name="last"/>, with zeros where nothing was called.</summary>
    public static IReadOnlyList<UsageDayDto> FillDays(DateOnly first, DateOnly last, IEnumerable<UsageDayDto> found)
    {
        var byDay = found.ToDictionary(d => d.Date);
        var days = new List<UsageDayDto>();
        for (var day = first; day <= last; day = day.AddDays(1))
            days.Add(byDay.GetValueOrDefault(day) ?? new UsageDayDto(day, 0, 0, 0, 0, 0, 0, 0, 0));
        return days;
    }

    private IQueryable<ApiUsageRecord> InRange(Guid clientId, DateTimeOffset from, DateTimeOffset to) =>
        db.ApiUsageRecords.AsNoTracking().Where(x => x.ApiClientId == clientId && x.OccurredAtUtc >= from && x.OccurredAtUtc < to);
}
