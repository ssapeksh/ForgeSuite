using System.ComponentModel.DataAnnotations;

namespace ForgeSuite.Modules.FlowForge.Api.Contracts;

// Validation attributes target the constructor parameters: MVC validates record parameters and
// throws if they are placed on the generated properties instead.
public sealed record CreateRequestDto(
    [Required, StringLength(160, MinimumLength = 3)] string Title,
    [Required, StringLength(4000, MinimumLength = 3)] string Description
);
