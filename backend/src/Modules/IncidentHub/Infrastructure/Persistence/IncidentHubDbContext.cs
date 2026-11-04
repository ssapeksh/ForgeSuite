using ForgeSuite.Modules.IncidentHub.Domain;
using Microsoft.EntityFrameworkCore;

namespace ForgeSuite.Modules.IncidentHub.Infrastructure.Persistence;

public sealed class IncidentHubDbContext(DbContextOptions<IncidentHubDbContext> options) : DbContext(options)
{
    public const string Schema = IncidentHubModule.Schema;

    /// <summary>Human-readable incident numbers (INC-1001, …): a SQL SEQUENCE, so parallel reports never collide.</summary>
    public const string IncidentNumbersSequence = "IncidentNumbers";

    public DbSet<IncidentCategory> IncidentCategories => Set<IncidentCategory>();
    public DbSet<SlaPolicy> SlaPolicies => Set<SlaPolicy>();
    public DbSet<EscalationLevel> EscalationLevels => Set<EscalationLevel>();
    public DbSet<Incident> Incidents => Set<Incident>();
    public DbSet<IncidentStatusChange> IncidentStatusHistory => Set<IncidentStatusChange>();
    public DbSet<IncidentAssignmentChange> IncidentAssignmentHistory => Set<IncidentAssignmentChange>();
    public DbSet<IncidentComment> IncidentComments => Set<IncidentComment>();
    public DbSet<EscalationRecord> EscalationRecords => Set<EscalationRecord>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.HasSequence<long>(IncidentNumbersSequence).StartsAt(1001);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(IncidentHubDbContext).Assembly);
    }
}
