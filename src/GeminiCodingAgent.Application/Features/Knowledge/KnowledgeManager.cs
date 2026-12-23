using System.Diagnostics;
using GeminiCodingAgent.Application.Common;
using GeminiCodingAgent.Application.Features.Workspaces;
using GeminiCodingAgent.Application.Interfaces.AI;
using GeminiCodingAgent.Application.Interfaces.Knowledge;
using GeminiCodingAgent.Application.Interfaces.Persistence;
using GeminiCodingAgent.Application.Options;
using Microsoft.Extensions.Options;

namespace GeminiCodingAgent.Application.Features.Knowledge;

/// <summary>Index status, indexing requests and semantic search over code and past conversations (spec §6.6, §6.1.3).</summary>
public sealed class KnowledgeManager(
    WorkspaceManager workspaces,
    IKnowledgeRepository knowledge,
    IEmbeddingService embeddings,
    IAIUsageRepository usage,
    IUnitOfWork unitOfWork,
    KnowledgeQueue queue,
    IndexJobTracker tracker,
    IOptions<KnowledgeOptions> knowledgeOptions,
    IOptions<AIOptions> aiOptions,
    TimeProvider time)
{
    public const int MaxQueryLength = 1000;
    private readonly KnowledgeOptions _options = knowledgeOptions.Value;

    /// <summary>Queues (incremental) indexing. Does nothing if the workspace is already queued or being indexed.</summary>
    public async Task<IndexStatusDto> QueueIndexAsync(Guid userId, Guid workspaceId, CancellationToken ct)
    {
        await workspaces.GetOwnedAsync(userId, workspaceId, ct);
        if (tracker.TryQueue(workspaceId, time.GetUtcNow().UtcDateTime))
        {
            queue.Enqueue(new IndexWorkspaceJob(userId, workspaceId));
        }

        return await GetIndexStatusAsync(userId, workspaceId, ct);
    }

    public async Task<IndexStatusDto> GetIndexStatusAsync(Guid userId, Guid workspaceId, CancellationToken ct)
    {
        await workspaces.GetOwnedAsync(userId, workspaceId, ct);
        var stats = await knowledge.GetStatsAsync(workspaceId, ct);
        var run = tracker.Get(workspaceId);
        var state = run?.State ?? (stats.Files > 0 ? IndexState.Completed : IndexState.NotIndexed);
        return new IndexStatusDto(
            workspaceId,
            Name(state),
            stats.Files,
            stats.Chunks,
            stats.LastIndexedAt,
            stats.EmbeddingModel,
            embeddings.Model,
            run is null ? null : new IndexRunDto(
                Name(run.State), run.StartedAt, run.FinishedAt, run.FilesScanned, run.FilesIndexed, run.FilesRemoved,
                run.FilesSkipped, run.ChunksEmbedded, run.Truncated, run.Error));
    }

    public async Task<KnowledgeSearchResultDto> SearchAsync(Guid userId, KnowledgeSearchRequest request, CancellationToken ct)
    {
        var query = request.Query?.Trim() ?? string.Empty;
        if (query.Length == 0)
        {
            throw RequestValidationException.For("query", "Enter something to search for.");
        }

        if (query.Length > MaxQueryLength)
        {
            throw RequestValidationException.For("query", $"The search text can be at most {MaxQueryLength} characters.");
        }

        var scope = (request.Scope ?? (request.WorkspaceId is null ? "conversations" : "all")).Trim().ToLowerInvariant();
        if (scope is not ("code" or "conversations" or "all"))
        {
            throw RequestValidationException.For("scope", "Use code, conversations or all.");
        }

        var wantCode = scope is "code" or "all";
        if (wantCode && request.WorkspaceId is null)
        {
            throw RequestValidationException.For("workspaceId", "Choose a workspace to search code.");
        }

        var limit = Math.Clamp(request.Limit ?? _options.MaxSearchResults, 1, _options.MaxSearchResults);
        var indexed = false;
        if (wantCode)
        {
            await workspaces.GetOwnedAsync(userId, request.WorkspaceId!.Value, ct);
            indexed = (await knowledge.GetStatsAsync(request.WorkspaceId.Value, ct)).Chunks > 0;
            if (!indexed && scope == "code")
            {
                return new KnowledgeSearchResultDto([], [], false);
            }
        }

        var vector = await EmbedQueryAsync(userId, query, ct);
        IReadOnlyList<CodeHitDto> code = [];
        if (wantCode && indexed)
        {
            code = [.. (await knowledge.SearchCodeAsync(request.WorkspaceId!.Value, vector, embeddings.Model, embeddings.Dimensions, limit, ct))
                .Select(h => new CodeHitDto(h.Path, h.StartLine, h.EndLine, h.Symbol, h.Content, Math.Round(h.Score, 4)))];
        }

        IReadOnlyList<ConversationHitDto> conversations = [];
        if (scope is "conversations" or "all")
        {
            conversations = [.. (await knowledge.SearchConversationsAsync(userId, vector, embeddings.Model, embeddings.Dimensions, limit, ct))
                .Select(h => new ConversationHitDto(h.ConversationId, h.Title, h.Summary, h.UpdatedAt, Math.Round(h.Score, 4)))];
        }

        return new KnowledgeSearchResultDto(code, conversations, indexed);
    }

    private async Task<float[]> EmbedQueryAsync(Guid userId, string query, CancellationToken ct)
    {
        var stopwatch = Stopwatch.StartNew();
        var result = await embeddings.EmbedAsync([new EmbeddingInput(query)], EmbeddingPurpose.Query, ct);
        if (result.Vectors.Count != 1)
        {
            throw new AIProviderException("The embedding service did not return a vector for the search text.");
        }

        ProjectIndexer.RecordUsage(usage, aiOptions.Value, userId, result, stopwatch.ElapsedMilliseconds, time);
        await unitOfWork.SaveChangesAsync(ct);
        return result.Vectors[0];
    }

    private static string Name(IndexState state) => state switch
    {
        IndexState.NotIndexed => "not-indexed",
        _ => state.ToString().ToLowerInvariant(),
    };
}
