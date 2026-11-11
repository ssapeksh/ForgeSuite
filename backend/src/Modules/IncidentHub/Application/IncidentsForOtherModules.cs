using ForgeSuite.BuildingBlocks.Domain;
using ForgeSuite.Contracts.Incidents;
using ForgeSuite.Modules.IncidentHub.Domain;

namespace ForgeSuite.Modules.IncidentHub.Application;

/// <summary>
/// IncidentHub's side of <see cref="IIncidentReporter"/> (ADR-008): problems other modules run into, one open incident
/// per source. The reporter is the person whose action hit the problem (decision 2a); they become the incident's
/// reporter like anyone reporting by hand, with the same SLA policies and the same escalation.
/// </summary>
public sealed class IncidentsForOtherModules(IIncidentStore store, TimeProvider clock) : IIncidentReporter
{
    public async Task<IncidentReportResult> ReportForSourceAsync(IncidentReport report, CancellationToken cancellationToken = default)
    {
        var source = new IncidentSource(report.SourceType, report.SourceId.ToString("D"));
        var reporter = new IncidentActor(report.ReporterId, IsSupport: false, IsAdmin: false);

        // At most two rounds: the second only when a racing report opened the incident between our read and our insert.
        for (var round = 1; ; round++)
        {
            if (await store.FindOpenBySourceAsync(source, cancellationToken) is { } open)
            {
                // Still the same problem (not Closed, decision 1a): add to it, whatever its status or priority now.
                open.Comment(report.Description, reporter, clock);
                await store.SaveChangesAsync(cancellationToken);
                return new IncidentReportResult(open.Id, open.Number, Created: false);
            }

            var category = await store.FindCategoryByCodeAsync(report.CategoryCode, cancellationToken)
                ?? throw new DomainValidationException("incident.category_unknown", $"There is no incident category '{report.CategoryCode}'.");
            var priority = Map(report.Priority);
            var policy = SlaPolicy.Choose(await store.PoliciesForAsync(priority, cancellationToken), priority, category.Id, clock.GetUtcNow());
            var incident = Incident.Report(Truncate(report.Title, Incident.TitleMaxLength), Truncate(report.Description, Incident.DescriptionMaxLength),
                category, priority, policy, report.ReporterId, clock, source);
            if (await store.TryAddAsync(incident, cancellationToken))
                return new IncidentReportResult(incident.Id, incident.Number, Created: true);

            // UX_Incidents_OpenSource: someone else opened it between our read and our insert. Add to theirs.
            if (round > 1)
                throw new InvalidOperationException($"Source {source.Module} {source.Reference}: its open incident kept changing.");
        }
    }

    private static IncidentPriority Map(ReportedPriority priority) => priority switch
    {
        ReportedPriority.Critical => IncidentPriority.P1Critical,
        ReportedPriority.High => IncidentPriority.P2High,
        ReportedPriority.Medium => IncidentPriority.P3Medium,
        _ => IncidentPriority.P4Low,
    };

    private static string Truncate(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";
}
