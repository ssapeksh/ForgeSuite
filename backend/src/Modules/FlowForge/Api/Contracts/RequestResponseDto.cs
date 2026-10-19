using ForgeSuite.Modules.FlowForge.Domain;

namespace ForgeSuite.Modules.FlowForge.Api.Contracts;

public sealed record RequestResponseDto(
    Guid Id,
    string Title,
    string Description,
    RequestStatus Status,
    Guid CreatedBy,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc)
{
    public static RequestResponseDto FromEntity(BusinessRequest request) =>
        new(request.Id, request.Title, request.Description, request.Status,
            request.CreatedBy, request.CreatedAtUtc, request.UpdatedAtUtc);
}
