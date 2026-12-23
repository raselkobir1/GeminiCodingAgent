using GeminiCodingAgent.Application.Features.Agent;
using Microsoft.AspNetCore.Mvc;

namespace GeminiCodingAgent.WebAPI.Controllers;

public sealed record AgentProfileDto(string Name, string Title, string Description, bool ReadOnly);

/// <summary>The kinds of agent a task can be given to (Phase 7).</summary>
[ApiController]
[Route("api/agent/profiles")]
public sealed class AgentProfilesController : ControllerBase
{
    [HttpGet]
    public IReadOnlyList<AgentProfileDto> List() =>
        [.. AgentProfiles.All.Select(p => new AgentProfileDto(p.Name, p.Title, p.Description, p.ReadOnly))];
}
