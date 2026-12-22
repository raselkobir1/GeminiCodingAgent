using GeminiCodingAgent.Application.Features.Agent;
using GeminiCodingAgent.WebAPI.Extensions;
using Microsoft.AspNetCore.Mvc;

namespace GeminiCodingAgent.WebAPI.Controllers;

/// <summary>Which tools need approval. Path, secret and command checks apply regardless.</summary>
[ApiController]
[Route("api/tool-policies")]
public sealed class ToolPoliciesController(ToolPolicyManager policies) : ControllerBase
{
    [HttpGet]
    public Task<IReadOnlyList<ToolPolicyDto>> List([FromQuery] Guid? workspaceId, CancellationToken ct) =>
        policies.ListAsync(User.GetUserId(), workspaceId, ct);

    [HttpPut]
    public Task<IReadOnlyList<ToolPolicyDto>> Set(SetToolPolicyRequest request, CancellationToken ct) =>
        policies.SetAsync(User.GetUserId(), request, ct);
}
