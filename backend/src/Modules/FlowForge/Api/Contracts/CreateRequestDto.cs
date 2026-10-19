using System.ComponentModel.DataAnnotations;

namespace ForgeSuite.Modules.FlowForge.Api.Contracts;

public sealed record CreateRequestDto(
    [property: Required, StringLength(160, MinimumLength = 3)] string Title,
    [property: Required, StringLength(4000, MinimumLength = 3)] string Description
);
