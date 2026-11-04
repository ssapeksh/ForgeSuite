using ForgeSuite.Modules.IncidentHub.Application;
using ForgeSuite.Modules.IncidentHub.Domain;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace ForgeSuite.Modules.IncidentHub.Infrastructure.Persistence;

internal sealed class EscalationStore(IncidentHubDbContext db) : IEscalationStore
{
    public async Task<IReadOnlyList<EscalationLevel>> ActiveLevelsAsync(CancellationToken cancellationToken) =>
        await db.EscalationLevels.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.Stage).ToListAsync(cancellationToken);

    /// <summary>
    /// The coarse SQL filter (P3-2 decision 5a): past the first threshold of a target not yet met, with stages missing
    /// for it. "Past p %" is integer arithmetic on seconds, so SQL Server can evaluate it:
    /// elapsed × 100 ≥ target × p. The exact per-stage decision is <see cref="EscalationSchedule"/>, in C#.
    /// </summary>
    public async Task<IReadOnlyList<EscalationCandidate>> CandidatesAsync(DateTimeOffset now, int minPercent, int stageCount, long afterNumber,
        int batchSize, CancellationToken cancellationToken)
    {
        var rows = await db.Incidents.AsNoTracking()
            .Where(i => i.IncidentNumber > afterNumber && i.Status != IncidentStatus.Resolved && i.Status != IncidentStatus.Closed)
            .Where(i =>
                (i.FirstRespondedAtUtc == null && i.ResponseDueAtUtc != null
                 && (long)EF.Functions.DateDiffSecond(i.CreatedAtUtc, now) * 100
                    >= (long)EF.Functions.DateDiffSecond(i.CreatedAtUtc, i.ResponseDueAtUtc.Value) * minPercent
                 && i.Escalations.Count(e => e.TargetType == SlaTargetType.Response) < stageCount)
                || (i.ResolutionDueAtUtc != null
                    && (long)EF.Functions.DateDiffSecond(i.CreatedAtUtc, now) * 100
                       >= (long)EF.Functions.DateDiffSecond(i.CreatedAtUtc, i.ResolutionDueAtUtc.Value) * minPercent
                    && i.Escalations.Count(e => e.TargetType == SlaTargetType.Resolution) < stageCount))
            .OrderBy(i => i.IncidentNumber)
            .Take(batchSize)
            .Select(i => new
            {
                i.Id, i.IncidentNumber, i.AssigneeId, i.CreatedAtUtc, i.ResponseDueAtUtc, i.ResolutionDueAtUtc, i.FirstRespondedAtUtc,
                i.ResolvedAtUtc,
                Recorded = i.Escalations.Select(e => new { e.TargetType, e.Stage }).ToList(),
            })
            .ToListAsync(cancellationToken);

        return rows.Select(r => new EscalationCandidate(r.Id, r.IncidentNumber, r.AssigneeId,
                new SlaProgress(r.CreatedAtUtc, r.ResponseDueAtUtc, r.ResolutionDueAtUtc, r.FirstRespondedAtUtc, r.ResolvedAtUtc),
                r.Recorded.Select(e => (e.TargetType, e.Stage)).ToHashSet()))
            .ToList();
    }

    public async Task<IReadOnlySet<(SlaTargetType Type, int Stage)>> RecordedAsync(Guid incidentId, CancellationToken cancellationToken) =>
        (await db.EscalationRecords.AsNoTracking().Where(x => x.IncidentId == incidentId)
            .Select(x => new { x.TargetType, x.Stage }).ToListAsync(cancellationToken))
        .Select(x => (x.TargetType, x.Stage)).ToHashSet();

    public async Task<bool> TryAddAsync(EscalationRecord record, CancellationToken cancellationToken)
    {
        db.EscalationRecords.Add(record);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException e) when (e.InnerException is SqlException { Number: 2601 or 2627 })
        {
            // Someone recorded this stage first (unique index). Forget ours, so the next save doesn't retry it.
            db.Entry(record).State = EntityState.Detached;
            return false;
        }
    }
}
