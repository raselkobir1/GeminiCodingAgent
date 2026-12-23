using GeminiCodingAgent.Application.Features.Knowledge;
using GeminiCodingAgent.WebAPI.Extensions;
using Microsoft.AspNetCore.Mvc;

namespace GeminiCodingAgent.WebAPI.Controllers;

/// <summary>Project memory (Phase 6): workspace indexing and semantic search over code and past conversations.</summary>
[ApiController]
[Route("api")]
public sealed class KnowledgeController(KnowledgeManager knowledge, ConversationMemory memory) : ControllerBase
{
    /// <summary>Starts incremental indexing in the background. Only changed files are embedded again.</summary>
    [HttpPost("workspaces/{id:guid}/index")]
    public async Task<ActionResult<IndexStatusDto>> Index(Guid id, CancellationToken ct) =>
        Accepted(await knowledge.QueueIndexAsync(User.GetUserId(), id, ct));

    [HttpGet("workspaces/{id:guid}/index-status")]
    public Task<IndexStatusDto> IndexStatus(Guid id, CancellationToken ct) =>
        knowledge.GetIndexStatusAsync(User.GetUserId(), id, ct);

    [HttpPost("knowledge/search")]
    public Task<KnowledgeSearchResultDto> Search(KnowledgeSearchRequest request, CancellationToken ct) =>
        knowledge.SearchAsync(User.GetUserId(), request, ct);

    /// <summary>Writes the conversation's summary now (normally it is written in the background as the conversation grows).</summary>
    [HttpPost("conversations/{id:guid}/summarize")]
    public async Task<IActionResult> Summarize(Guid id, CancellationToken ct)
    {
        var written = await memory.SummarizeAsync(User.GetUserId(), id, force: true, ct);
        return written ? NoContent() : UnprocessableEntity(new ProblemDetails
        {
            Title = "Nothing to summarize",
            Detail = "The conversation was not found or has no answered messages yet.",
            Status = StatusCodes.Status422UnprocessableEntity,
        });
    }
}
