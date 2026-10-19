namespace ForgeSuite.Modules.FlowForge.Domain;

public sealed class BusinessRequest
{
    private BusinessRequest()
    {
        Title = string.Empty;
        Description = string.Empty;
    }

    // Time comes from a TimeProvider, never DateTimeOffset.UtcNow, so tests can control the clock.
    public BusinessRequest(string title, string description, Guid createdBy, TimeProvider clock)
    {
        Id = Guid.NewGuid();
        Title = title.Trim();
        Description = description.Trim();
        CreatedBy = createdBy;
        Status = RequestStatus.Draft;
        CreatedAtUtc = clock.GetUtcNow();
        UpdatedAtUtc = CreatedAtUtc;
    }

    public Guid Id { get; private set; }
    public string Title { get; private set; }
    public string Description { get; private set; }
    public RequestStatus Status { get; private set; }
    public Guid CreatedBy { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }

    public void UpdateDraft(string title, string description, TimeProvider clock)
    {
        if (Status != RequestStatus.Draft)
            throw new InvalidOperationException("Only draft requests can be edited.");

        Title = title.Trim();
        Description = description.Trim();
        UpdatedAtUtc = clock.GetUtcNow();
    }

    public void Submit(TimeProvider clock)
    {
        if (Status != RequestStatus.Draft)
            throw new InvalidOperationException("Only draft requests can be submitted.");

        Status = RequestStatus.PendingApproval;
        UpdatedAtUtc = clock.GetUtcNow();
    }

    public void Approve(TimeProvider clock)
    {
        if (Status != RequestStatus.PendingApproval)
            throw new InvalidOperationException("Only pending requests can be approved.");

        Status = RequestStatus.Approved;
        UpdatedAtUtc = clock.GetUtcNow();
    }

    public void Reject(TimeProvider clock)
    {
        if (Status != RequestStatus.PendingApproval)
            throw new InvalidOperationException("Only pending requests can be rejected.");

        Status = RequestStatus.Rejected;
        UpdatedAtUtc = clock.GetUtcNow();
    }
}
