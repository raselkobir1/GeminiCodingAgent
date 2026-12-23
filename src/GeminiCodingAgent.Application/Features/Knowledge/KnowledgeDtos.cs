namespace GeminiCodingAgent.Application.Features.Knowledge;

public sealed record IndexStatusDto(
    Guid WorkspaceId,
    string State,
    int IndexedFiles,
    int Chunks,
    DateTime? LastIndexedAt,
    string? EmbeddingModel,
    string ActiveEmbeddingModel,
    IndexRunDto? CurrentRun);

public sealed record IndexRunDto(
    string State,
    DateTime? StartedAt,
    DateTime? FinishedAt,
    int FilesScanned,
    int FilesIndexed,
    int FilesRemoved,
    int FilesSkipped,
    int ChunksEmbedded,
    bool Truncated,
    string? Error);

/// <summary>Scope: "code", "conversations" or "all" (default "all", or "conversations" without a workspace).</summary>
public sealed record KnowledgeSearchRequest(string Query, Guid? WorkspaceId = null, string? Scope = null, int? Limit = null);

public sealed record CodeHitDto(string Path, int StartLine, int EndLine, string? Symbol, string Content, double Score);

public sealed record ConversationHitDto(Guid ConversationId, string Title, string Summary, DateTime UpdatedAt, double Score);

public sealed record KnowledgeSearchResultDto(
    IReadOnlyList<CodeHitDto> Code, IReadOnlyList<ConversationHitDto> Conversations, bool WorkspaceIndexed);
