using GeminiCodingAgent.Domain.Common;

namespace GeminiCodingAgent.Domain.Entities;

/// <summary>A workspace file that has been indexed for semantic search (spec §6.6).</summary>
public sealed class ProjectFile : Entity
{
    public const int MaxPathLength = 1000;

    private ProjectFile()
    {
    }

    public ProjectFile(Guid workspaceId, string path, string sha256, long sizeBytes, int chunkCount, string embeddingModel, int dimensions, DateTime indexedAtUtc)
    {
        WorkspaceId = workspaceId;
        Path = path;
        Update(sha256, sizeBytes, chunkCount, embeddingModel, dimensions, indexedAtUtc);
    }

    public Guid WorkspaceId { get; private set; }

    /// <summary>Path relative to the workspace root, with '/' separators.</summary>
    public string Path { get; private set; } = string.Empty;

    public string Sha256 { get; private set; } = string.Empty;

    public long SizeBytes { get; private set; }

    public int ChunkCount { get; private set; }

    public string EmbeddingModel { get; private set; } = string.Empty;

    public int Dimensions { get; private set; }

    public DateTime IndexedAt { get; private set; }

    public void Update(string sha256, long sizeBytes, int chunkCount, string embeddingModel, int dimensions, DateTime indexedAtUtc)
    {
        Sha256 = sha256;
        SizeBytes = sizeBytes;
        ChunkCount = chunkCount;
        EmbeddingModel = embeddingModel;
        Dimensions = dimensions;
        IndexedAt = indexedAtUtc;
    }
}

/// <summary>
/// One searchable piece of a file. The embedding vector lives in the database column "Embedding" (pgvector)
/// and is written and searched with SQL by the knowledge repository.
/// </summary>
public sealed class ProjectCodeChunk : Entity
{
    private ProjectCodeChunk()
    {
    }

    public ProjectCodeChunk(
        Guid workspaceId, Guid projectFileId, string path, int chunkIndex, int startLine, int endLine,
        string? symbol, string content, string embeddingModel, int dimensions, DateTime indexedAtUtc)
    {
        WorkspaceId = workspaceId;
        ProjectFileId = projectFileId;
        Path = path;
        ChunkIndex = chunkIndex;
        StartLine = startLine;
        EndLine = endLine;
        Symbol = symbol;
        Content = content;
        EmbeddingModel = embeddingModel;
        Dimensions = dimensions;
        IndexedAt = indexedAtUtc;
    }

    public Guid WorkspaceId { get; private set; }

    public Guid ProjectFileId { get; private set; }

    public string Path { get; private set; } = string.Empty;

    public int ChunkIndex { get; private set; }

    public int StartLine { get; private set; }

    public int EndLine { get; private set; }

    /// <summary>The type or member the chunk covers, for example "OrderService.PlaceOrderAsync", when known.</summary>
    public string? Symbol { get; private set; }

    public string Content { get; private set; } = string.Empty;

    public string EmbeddingModel { get; private set; } = string.Empty;

    public int Dimensions { get; private set; }

    public DateTime IndexedAt { get; private set; }
}

/// <summary>A short summary of a conversation, embedded for semantic search over past conversations (spec §6.1.3).</summary>
public sealed class ConversationSummary : Entity
{
    public const int MaxSummaryLength = 4000;

    private ConversationSummary()
    {
    }

    public ConversationSummary(Guid conversationId, Guid userId, string summary, int messageCount, string embeddingModel, int dimensions, DateTime updatedAtUtc)
    {
        ConversationId = conversationId;
        UserId = userId;
        Update(summary, messageCount, embeddingModel, dimensions, updatedAtUtc);
    }

    public Guid ConversationId { get; private set; }

    public Guid UserId { get; private set; }

    public string Summary { get; private set; } = string.Empty;

    /// <summary>How many messages the summary covers.</summary>
    public int MessageCount { get; private set; }

    public string EmbeddingModel { get; private set; } = string.Empty;

    public int Dimensions { get; private set; }

    public DateTime UpdatedAt { get; private set; }

    public void Update(string summary, int messageCount, string embeddingModel, int dimensions, DateTime updatedAtUtc)
    {
        var trimmed = (summary ?? string.Empty).Trim();
        Summary = trimmed.Length <= MaxSummaryLength ? trimmed : trimmed[..MaxSummaryLength];
        MessageCount = messageCount;
        EmbeddingModel = embeddingModel;
        Dimensions = dimensions;
        UpdatedAt = updatedAtUtc;
    }
}
