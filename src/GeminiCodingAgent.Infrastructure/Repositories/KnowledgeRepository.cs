using System.Globalization;
using System.Text;
using GeminiCodingAgent.Application.Interfaces.Knowledge;
using GeminiCodingAgent.Domain.Entities;
using GeminiCodingAgent.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace GeminiCodingAgent.Infrastructure.Repositories;

/// <summary>
/// Project index and conversation summaries. Metadata goes through EF; the pgvector "Embedding" columns are
/// written and searched with SQL (cosine distance, <c>&lt;=&gt;</c>), always filtered by embedding model and dimensions.
/// </summary>
internal sealed class KnowledgeRepository(AppDbContext db) : IKnowledgeRepository
{
    public async Task<IReadOnlyList<ProjectFile>> ListFilesAsync(Guid workspaceId, CancellationToken cancellationToken) =>
        await db.ProjectFiles.AsNoTracking().Where(f => f.WorkspaceId == workspaceId).ToListAsync(cancellationToken);

    public async Task ReplaceFileAsync(ProjectFile file, IReadOnlyList<EmbeddedChunk> chunks, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var connection = (NpgsqlConnection)db.Database.GetDbConnection();
        var tx = (NpgsqlTransaction)transaction.GetDbTransaction();

        Guid fileId;
        await using (var upsert = new NpgsqlCommand(
            """
            INSERT INTO "ProjectFiles" ("Id", "WorkspaceId", "Path", "Sha256", "SizeBytes", "ChunkCount", "EmbeddingModel", "Dimensions", "IndexedAt")
            VALUES (@id, @ws, @path, @sha, @size, @count, @model, @dims, @at)
            ON CONFLICT ("WorkspaceId", "Path") DO UPDATE SET
                "Sha256" = EXCLUDED."Sha256", "SizeBytes" = EXCLUDED."SizeBytes", "ChunkCount" = EXCLUDED."ChunkCount",
                "EmbeddingModel" = EXCLUDED."EmbeddingModel", "Dimensions" = EXCLUDED."Dimensions", "IndexedAt" = EXCLUDED."IndexedAt"
            RETURNING "Id"
            """, connection, tx))
        {
            upsert.Parameters.AddWithValue("id", file.Id);
            upsert.Parameters.AddWithValue("ws", file.WorkspaceId);
            upsert.Parameters.AddWithValue("path", file.Path);
            upsert.Parameters.AddWithValue("sha", file.Sha256);
            upsert.Parameters.AddWithValue("size", file.SizeBytes);
            upsert.Parameters.AddWithValue("count", file.ChunkCount);
            upsert.Parameters.AddWithValue("model", file.EmbeddingModel);
            upsert.Parameters.AddWithValue("dims", file.Dimensions);
            upsert.Parameters.AddWithValue("at", file.IndexedAt);
            fileId = (Guid)(await upsert.ExecuteScalarAsync(cancellationToken))!;
        }

        await using (var delete = new NpgsqlCommand("""DELETE FROM "ProjectCodeChunks" WHERE "ProjectFileId" = @id""", connection, tx))
        {
            delete.Parameters.AddWithValue("id", fileId);
            await delete.ExecuteNonQueryAsync(cancellationToken);
        }

        if (chunks.Count > 0)
        {
            await using var batch = new NpgsqlBatch(connection, tx);
            for (var i = 0; i < chunks.Count; i++)
            {
                var (chunk, vector) = (chunks[i].Chunk, chunks[i].Vector);
                var command = new NpgsqlBatchCommand(
                    """
                    INSERT INTO "ProjectCodeChunks" ("Id", "WorkspaceId", "ProjectFileId", "Path", "ChunkIndex", "StartLine", "EndLine",
                        "Symbol", "Content", "EmbeddingModel", "Dimensions", "IndexedAt", "Embedding")
                    VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13::vector)
                    """);
                command.Parameters.Add(new NpgsqlParameter { Value = Guid.CreateVersion7() });
                command.Parameters.Add(new NpgsqlParameter { Value = file.WorkspaceId });
                command.Parameters.Add(new NpgsqlParameter { Value = fileId });
                command.Parameters.Add(new NpgsqlParameter { Value = file.Path });
                command.Parameters.Add(new NpgsqlParameter { Value = i });
                command.Parameters.Add(new NpgsqlParameter { Value = chunk.StartLine });
                command.Parameters.Add(new NpgsqlParameter { Value = chunk.EndLine });
                command.Parameters.Add(new NpgsqlParameter { Value = (object?)Truncate(chunk.Symbol, 300) ?? DBNull.Value });
                command.Parameters.Add(new NpgsqlParameter { Value = StripNul(chunk.Content) });
                command.Parameters.Add(new NpgsqlParameter { Value = file.EmbeddingModel });
                command.Parameters.Add(new NpgsqlParameter { Value = file.Dimensions });
                command.Parameters.Add(new NpgsqlParameter { Value = file.IndexedAt });
                command.Parameters.Add(new NpgsqlParameter { Value = ToVectorLiteral(vector) });
                batch.BatchCommands.Add(command);
            }

            await batch.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    public async Task RemoveFilesAsync(Guid workspaceId, IReadOnlyCollection<string> paths, CancellationToken cancellationToken)
    {
        foreach (var part in paths.Chunk(500))
        {
            await db.ProjectFiles.Where(f => f.WorkspaceId == workspaceId && part.Contains(f.Path)).ExecuteDeleteAsync(cancellationToken);
        }
    }

    public Task ClearWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken) =>
        db.ProjectFiles.Where(f => f.WorkspaceId == workspaceId).ExecuteDeleteAsync(cancellationToken);

    public async Task<KnowledgeIndexStats> GetStatsAsync(Guid workspaceId, CancellationToken cancellationToken)
    {
        var stats = await db.ProjectFiles.AsNoTracking()
            .Where(f => f.WorkspaceId == workspaceId)
            .GroupBy(_ => 1)
            .Select(g => new { Files = g.Count(), Chunks = g.Sum(f => f.ChunkCount), Last = g.Max(f => f.IndexedAt), Model = g.Max(f => f.EmbeddingModel) })
            .FirstOrDefaultAsync(cancellationToken);
        return stats is null
            ? new KnowledgeIndexStats(0, 0, null, null)
            : new KnowledgeIndexStats(stats.Files, stats.Chunks, stats.Last, stats.Model);
    }

    public async Task<IReadOnlyList<CodeSearchHit>> SearchCodeAsync(
        Guid workspaceId, float[] query, string model, int dimensions, int limit, CancellationToken cancellationToken)
    {
        await using var command = await CreateCommandAsync(
            """
            SELECT "Path", "StartLine", "EndLine", "Symbol", "Content", 1 - ("Embedding" <=> @q::vector) AS score
            FROM "ProjectCodeChunks"
            WHERE "WorkspaceId" = @ws AND "EmbeddingModel" = @model AND "Dimensions" = @dims
            ORDER BY "Embedding" <=> @q::vector
            LIMIT @limit
            """, cancellationToken);
        command.Parameters.AddWithValue("q", ToVectorLiteral(query));
        command.Parameters.AddWithValue("ws", workspaceId);
        command.Parameters.AddWithValue("model", model);
        command.Parameters.AddWithValue("dims", dimensions);
        command.Parameters.AddWithValue("limit", limit);

        var hits = new List<CodeSearchHit>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            hits.Add(new CodeSearchHit(
                reader.GetString(0), reader.GetInt32(1), reader.GetInt32(2), reader.IsDBNull(3) ? null : reader.GetString(3),
                reader.GetString(4), reader.GetDouble(5)));
        }

        return hits;
    }

    public Task<ConversationSummary?> GetSummaryAsync(Guid conversationId, CancellationToken cancellationToken) =>
        db.ConversationSummaries.AsNoTracking().FirstOrDefaultAsync(s => s.ConversationId == conversationId, cancellationToken);

    public async Task<IReadOnlyList<ConversationSummary>> GetSummariesAsync(
        Guid userId, IReadOnlyCollection<Guid> conversationIds, CancellationToken cancellationToken) =>
        await db.ConversationSummaries.AsNoTracking()
            .Where(s => s.UserId == userId && conversationIds.Contains(s.ConversationId))
            .ToListAsync(cancellationToken);

    public async Task SaveSummaryAsync(ConversationSummary summary, float[] vector, CancellationToken cancellationToken)
    {
        await using var command = await CreateCommandAsync(
            """
            INSERT INTO "ConversationSummaries" ("Id", "ConversationId", "UserId", "Summary", "MessageCount", "EmbeddingModel", "Dimensions", "UpdatedAt", "Embedding")
            VALUES (@id, @conversation, @user, @summary, @count, @model, @dims, @at, @vector::vector)
            ON CONFLICT ("ConversationId") DO UPDATE SET
                "Summary" = EXCLUDED."Summary", "MessageCount" = EXCLUDED."MessageCount", "EmbeddingModel" = EXCLUDED."EmbeddingModel",
                "Dimensions" = EXCLUDED."Dimensions", "UpdatedAt" = EXCLUDED."UpdatedAt", "Embedding" = EXCLUDED."Embedding"
            """, cancellationToken);
        command.Parameters.AddWithValue("id", summary.Id);
        command.Parameters.AddWithValue("conversation", summary.ConversationId);
        command.Parameters.AddWithValue("user", summary.UserId);
        command.Parameters.AddWithValue("summary", StripNul(summary.Summary));
        command.Parameters.AddWithValue("count", summary.MessageCount);
        command.Parameters.AddWithValue("model", summary.EmbeddingModel);
        command.Parameters.AddWithValue("dims", summary.Dimensions);
        command.Parameters.AddWithValue("at", summary.UpdatedAt);
        command.Parameters.AddWithValue("vector", ToVectorLiteral(vector));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ConversationSearchHit>> SearchConversationsAsync(
        Guid userId, float[] query, string model, int dimensions, int limit, CancellationToken cancellationToken)
    {
        await using var command = await CreateCommandAsync(
            """
            SELECT s."ConversationId", c."Title", s."Summary", c."UpdatedAt", 1 - (s."Embedding" <=> @q::vector) AS score
            FROM "ConversationSummaries" s
            JOIN "Conversations" c ON c."Id" = s."ConversationId"
            WHERE s."UserId" = @user AND s."EmbeddingModel" = @model AND s."Dimensions" = @dims
            ORDER BY s."Embedding" <=> @q::vector
            LIMIT @limit
            """, cancellationToken);
        command.Parameters.AddWithValue("q", ToVectorLiteral(query));
        command.Parameters.AddWithValue("user", userId);
        command.Parameters.AddWithValue("model", model);
        command.Parameters.AddWithValue("dims", dimensions);
        command.Parameters.AddWithValue("limit", limit);

        var hits = new List<ConversationSearchHit>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            hits.Add(new ConversationSearchHit(reader.GetGuid(0), reader.GetString(1), reader.GetString(2), reader.GetDateTime(3), reader.GetDouble(4)));
        }

        return hits;
    }

    /// <summary>pgvector text format: "[0.1,0.2,...]".</summary>
    internal static string ToVectorLiteral(float[] vector)
    {
        var text = new StringBuilder(vector.Length * 10).Append('[');
        for (var i = 0; i < vector.Length; i++)
        {
            if (i > 0)
            {
                text.Append(',');
            }

            text.Append(float.IsFinite(vector[i]) ? vector[i].ToString("R", CultureInfo.InvariantCulture) : "0");
        }

        return text.Append(']').ToString();
    }

    private async Task<NpgsqlCommand> CreateCommandAsync(string sql, CancellationToken cancellationToken)
    {
        await db.Database.OpenConnectionAsync(cancellationToken);
        var connection = (NpgsqlConnection)db.Database.GetDbConnection();
        var command = new NpgsqlCommand(sql, connection);
        if (db.Database.CurrentTransaction?.GetDbTransaction() is NpgsqlTransaction tx)
        {
            command.Transaction = tx;
        }

        return command;
    }

    private static string? Truncate(string? text, int max) => text is null || text.Length <= max ? text : text[..max];

    /// <summary>PostgreSQL text cannot hold NUL characters.</summary>
    private static string StripNul(string text) => text.Contains('\0', StringComparison.Ordinal) ? text.Replace("\0", string.Empty, StringComparison.Ordinal) : text;
}
