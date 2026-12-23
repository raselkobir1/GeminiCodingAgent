using GeminiCodingAgent.Domain.Entities;

namespace GeminiCodingAgent.Application.Interfaces.Knowledge;

/// <summary>A piece of a file to embed. Lines are 1-based and inclusive.</summary>
public sealed record CodeChunk(int StartLine, int EndLine, string? Symbol, string Content);

/// <summary>Splits a file into chunks: by type/member for C#, otherwise by line windows (spec §6.6).</summary>
public interface ICodeChunker
{
    IReadOnlyList<CodeChunk> Chunk(string path, string text);
}

/// <summary>A chunk ready to store, with its vector.</summary>
public sealed record EmbeddedChunk(CodeChunk Chunk, float[] Vector);

public sealed record CodeSearchHit(string Path, int StartLine, int EndLine, string? Symbol, string Content, double Score);

public sealed record ConversationSearchHit(Guid ConversationId, string Title, string Summary, DateTime UpdatedAt, double Score);

public sealed record KnowledgeIndexStats(int Files, int Chunks, DateTime? LastIndexedAt, string? EmbeddingModel);

/// <summary>
/// Indexed files, chunks and conversation summaries. Vectors are stored in pgvector columns, so writes and
/// searches use SQL inside the implementation.
/// </summary>
public interface IKnowledgeRepository
{
    /// <summary>Indexed files of a workspace, read-only.</summary>
    Task<IReadOnlyList<ProjectFile>> ListFilesAsync(Guid workspaceId, CancellationToken cancellationToken);

    /// <summary>Saves a file's metadata and replaces its chunks, in one transaction.</summary>
    Task ReplaceFileAsync(ProjectFile file, IReadOnlyList<EmbeddedChunk> chunks, CancellationToken cancellationToken);

    Task RemoveFilesAsync(Guid workspaceId, IReadOnlyCollection<string> paths, CancellationToken cancellationToken);

    /// <summary>Removes the whole index of a workspace (used when the embedding model changes).</summary>
    Task ClearWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken);

    Task<KnowledgeIndexStats> GetStatsAsync(Guid workspaceId, CancellationToken cancellationToken);

    /// <summary>Nearest chunks by cosine similarity, only among chunks made with <paramref name="model"/>.</summary>
    Task<IReadOnlyList<CodeSearchHit>> SearchCodeAsync(
        Guid workspaceId, float[] query, string model, int dimensions, int limit, CancellationToken cancellationToken);

    Task<ConversationSummary?> GetSummaryAsync(Guid conversationId, CancellationToken cancellationToken);

    /// <summary>Read-only summaries of the user's conversations.</summary>
    Task<IReadOnlyList<ConversationSummary>> GetSummariesAsync(Guid userId, IReadOnlyCollection<Guid> conversationIds, CancellationToken cancellationToken);

    /// <summary>Inserts or updates the summary and its vector.</summary>
    Task SaveSummaryAsync(ConversationSummary summary, float[] vector, CancellationToken cancellationToken);

    Task<IReadOnlyList<ConversationSearchHit>> SearchConversationsAsync(
        Guid userId, float[] query, string model, int dimensions, int limit, CancellationToken cancellationToken);
}
