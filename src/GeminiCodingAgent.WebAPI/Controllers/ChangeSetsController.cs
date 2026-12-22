using GeminiCodingAgent.Application.Features.Agent;
using GeminiCodingAgent.WebAPI.Extensions;
using Microsoft.AspNetCore.Mvc;

namespace GeminiCodingAgent.WebAPI.Controllers;

/// <summary>Files changed by an agent run, with diffs, and undo.</summary>
[ApiController]
[Route("api/change-sets")]
public sealed class ChangeSetsController(ChangeSetManager changeSets) : ControllerBase
{
    [HttpGet("{id:guid}")]
    public Task<ChangeSetDto> Get(Guid id, CancellationToken ct) => changeSets.GetAsync(User.GetUserId(), id, ct);

    /// <summary>Restores the original files. Files changed since the agent wrote them are left alone and reported.</summary>
    [HttpPost("{id:guid}/revert")]
    public Task<RevertResultDto> Revert(Guid id, CancellationToken ct) => changeSets.RevertAsync(User.GetUserId(), id, ct);
}
