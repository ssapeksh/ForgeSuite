using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.Modules.DevGate.Api.Contracts;
using ForgeSuite.Modules.DevGate.Application;
using ForgeSuite.Modules.DevGate.Domain;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace ForgeSuite.Modules.DevGate.Api;

/// <summary>
/// "Does my key work, and what may it do?" (ADR-018). The first call a partner makes; needs no scope. Answered from
/// what the key handler already loaded, so it costs no extra query.
/// </summary>
[ApiController]
[ExternalApi]
[Route(ExternalApi.RoutePrefix)]
public sealed class ExternalWhoAmIController : ControllerBase
{
    [HttpGet("whoami")]
    [ProducesResponseType(typeof(ExternalWhoAmIDto), StatusCodes.Status200OK)]
    public ExternalWhoAmIDto WhoAmI()
    {
        var caller = HttpContext.Features.Get<ExternalCaller>()
                     ?? throw new InvalidOperationException("An external endpoint ran without an authenticated API key.");
        var limit = caller.RateLimit;
        return new ExternalWhoAmIDto(caller.ClientId, caller.ClientName, ApiKeyFormat.Display(caller.KeyId, caller.KeyHint), caller.KeyExpiresAtUtc,
            caller.Scopes, caller.PlanCode, new ExternalRateLimitDto(limit.Algorithm, limit.PermitLimit, limit.WindowSeconds));
    }
}
