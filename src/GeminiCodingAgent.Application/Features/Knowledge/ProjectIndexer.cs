using System.Diagnostics;
using GeminiCodingAgent.Application.Features.Workspaces;
using GeminiCodingAgent.Application.Interfaces.AI;
using GeminiCodingAgent.Application.Interfaces.FileSystem;
using GeminiCodingAgent.Application.Interfaces.Knowledge;
using GeminiCodingAgent.Application.Interfaces.Persistence;
using GeminiCodingAgent.Application.Options;
using GeminiCodingAgent.Application.Security;
using GeminiCodingAgent.Domain.Entities;
using Microsoft.Extensions.Options;

namespace GeminiCodingAgent.Application.Features.Knowledge;

/// <summary>
/// Incremental indexing of a workspace (spec §6.6): only files whose SHA-256 changed are chunked and embedded,
/// chunks of deleted files are removed, and a change of embedding model re-indexes everything. Files go
/// through the same hiding rules as browsing, so secret, excluded and build files are never indexed.
/// </summary>
public sealed class ProjectIndexer(
    WorkspaceManager workspaces,
    IFileSystem fileSystem,
    PathGuard guard,
    ICodeChunker chunker,
    IEmbeddingService embeddings,
    IKnowledgeRepository knowledge,
    IAIUsageRepository usage,
    IUnitOfWork unitOfWork,
    IOptions<KnowledgeOptions> knowledgeOptions,
    IOptions<AIOptions> aiOptions,
    TimeProvider time)
{
    private readonly KnowledgeOptions _options = knowledgeOptions.Value;

    public async Task IndexAsync(Guid userId, Guid workspaceId, IndexProgress progress, CancellationToken ct)
    {
        var workspace = await workspaces.GetOwnedAsync(userId, workspaceId, ct);
        if (!fileSystem.DirectoryExists(workspace.RootPath))
        {
            throw new InvalidOperationException("The workspace folder no longer exists.");
        }

        var existing = (await knowledge.ListFilesAsync(workspaceId, ct)).ToDictionary(f => f.Path, PathGuard.PathComparer);
        if (existing.Values.Any(f => f.EmbeddingModel != embeddings.Model || f.Dimensions != embeddings.Dimensions))
        {
            // Vectors from different models cannot be compared: start over (spec §6.6 model safety).
            await knowledge.ClearWorkspaceAsync(workspaceId, ct);
            existing.Clear();
        }

        var seen = new HashSet<string>(PathGuard.PathComparer);
        var pending = new List<PendingFile>();
        var pendingChunks = 0;
        var truncated = false;

        foreach (var file in EnumerateFiles(workspace))
        {
            ct.ThrowIfCancellationRequested();
            if (seen.Count >= _options.MaxFilesPerWorkspace)
            {
                truncated = true;
                break;
            }

            seen.Add(file.RelativePath);
            Report(progress, p => p.FilesScanned++);

            byte[] bytes;
            try
            {
                bytes = await fileSystem.ReadAllBytesAsync(file.FullPath, ct);
            }
            catch (IOException)
            {
                Report(progress, p => p.FilesSkipped++);
                continue;
            }
            catch (UnauthorizedAccessException)
            {
                Report(progress, p => p.FilesSkipped++);
                continue;
            }

            if (TextFileDecoder.LooksBinary(bytes))
            {
                Report(progress, p => p.FilesSkipped++);
                continue;
            }

            var hash = TextFileDecoder.Sha256(bytes);
            if (existing.TryGetValue(file.RelativePath, out var known) && known.Sha256 == hash)
            {
                continue;
            }

            var chunks = chunker.Chunk(file.RelativePath, TextFileDecoder.Decode(bytes));
            pending.Add(new PendingFile(file.RelativePath, hash, bytes.Length, chunks, known));
            pendingChunks += chunks.Count;
            if (pendingChunks >= _options.EmbeddingBatchSize)
            {
                await FlushAsync(userId, workspaceId, pending, progress, ct);
                pendingChunks = 0;
            }
        }

        await FlushAsync(userId, workspaceId, pending, progress, ct);

        if (!truncated)
        {
            var removed = existing.Keys.Where(p => !seen.Contains(p)).ToList();
            if (removed.Count > 0)
            {
                await knowledge.RemoveFilesAsync(workspaceId, removed, ct);
                Report(progress, p => p.FilesRemoved += removed.Count);
            }
        }

        Report(progress, p => p.Truncated = truncated);
    }

    /// <summary>Embeds the chunks of the pending files (in batches) and stores each file.</summary>
    private async Task FlushAsync(Guid userId, Guid workspaceId, List<PendingFile> pending, IndexProgress progress, CancellationToken ct)
    {
        if (pending.Count == 0)
        {
            return;
        }

        var inputs = pending
            .SelectMany(f => f.Chunks.Select(c => new EmbeddingInput(c.Content, c.Symbol is null ? f.Path : $"{f.Path} {c.Symbol}")))
            .ToList();
        var vectors = new List<float[]>(inputs.Count);
        foreach (var batch in inputs.Chunk(Math.Max(1, _options.EmbeddingBatchSize)))
        {
            vectors.AddRange(await EmbedAsync(userId, batch, ct));
        }

        var now = time.GetUtcNow().UtcDateTime;
        var offset = 0;
        foreach (var file in pending)
        {
            var embedded = file.Chunks.Select((c, i) => new EmbeddedChunk(c, vectors[offset + i])).ToList();
            offset += file.Chunks.Count;

            var entity = file.Existing ?? new ProjectFile(workspaceId, file.Path, file.Hash, file.Size, embedded.Count, embeddings.Model, embeddings.Dimensions, now);
            entity.Update(file.Hash, file.Size, embedded.Count, embeddings.Model, embeddings.Dimensions, now);
            await knowledge.ReplaceFileAsync(entity, embedded, ct);
            Report(progress, p =>
            {
                p.FilesIndexed++;
                p.ChunksEmbedded += embedded.Count;
            });
        }

        pending.Clear();
    }

    private async Task<IReadOnlyList<float[]>> EmbedAsync(Guid userId, IReadOnlyList<EmbeddingInput> batch, CancellationToken ct)
    {
        var stopwatch = Stopwatch.StartNew();
        var result = await embeddings.EmbedAsync(batch, EmbeddingPurpose.Document, ct);
        if (result.Vectors.Count != batch.Count)
        {
            throw new Common.AIProviderException($"The embedding service returned {result.Vectors.Count} vectors for {batch.Count} texts.");
        }

        RecordUsage(usage, aiOptions.Value, userId, result, stopwatch.ElapsedMilliseconds, time);
        await unitOfWork.SaveChangesAsync(ct);
        return result.Vectors;
    }

    internal static void RecordUsage(IAIUsageRepository usage, AIOptions ai, Guid userId, EmbeddingResult result, long latencyMs, TimeProvider time) =>
        usage.Add(new AIUsageRecord(
            userId, null, null, result.Model, "embedding", result.InputTokens, 0, 0, 0, result.InputTokens,
            ai.EstimateCost(result.Model, result.InputTokens, 0, 0), latencyMs, time.GetUtcNow().UtcDateTime));

    /// <summary>Indexable files in a stable order, using the browse rules (hidden, secret, excluded and link entries are skipped).</summary>
    private IEnumerable<(string FullPath, string RelativePath)> EnumerateFiles(Workspace workspace)
    {
        var exclusions = guard.BuildExclusions(workspace.ExcludedDirectories);
        var extensions = new HashSet<string>(_options.IndexedExtensions, StringComparer.OrdinalIgnoreCase);
        var skipped = new HashSet<string>(_options.SkippedFileNames, StringComparer.OrdinalIgnoreCase);
        var maxBytes = _options.MaxFileSizeKB * 1024L;
        var pending = new Stack<(string Full, string Relative)>();
        pending.Push((workspace.RootPath, string.Empty));
        while (pending.Count > 0)
        {
            var (directory, relativeDirectory) = pending.Pop();
            IReadOnlyList<FileSystemEntry> entries;
            try
            {
                entries = fileSystem.GetEntries(directory);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            var visible = entries
                .Where(e => !guard.IsHidden(Join(relativeDirectory, e.Name), e.Name, e.IsDirectory, e.IsLink, exclusions))
                .OrderBy(e => e.Name, StringComparer.Ordinal)
                .ToList();
            foreach (var folder in visible.Where(e => e.IsDirectory).Reverse())
            {
                pending.Push((folder.FullPath, Join(relativeDirectory, folder.Name)));
            }

            foreach (var file in visible.Where(e => !e.IsDirectory))
            {
                if (file.Length > maxBytes || file.Length == 0 || skipped.Contains(file.Name) || !guard.IsReadableFileName(file.Name)
                    || !IsIndexedExtension(file.Name, extensions) || file.Name.EndsWith(".min.js", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                yield return (file.FullPath, Join(relativeDirectory, file.Name));
            }
        }
    }

    private static bool IsIndexedExtension(string fileName, HashSet<string> extensions)
    {
        if (string.Equals(fileName, "Dockerfile", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var extension = Path.GetExtension(fileName);
        return extension.Length > 0 && extensions.Contains(extension);
    }

    private static void Report(IndexProgress progress, Action<IndexProgress> update)
    {
        lock (progress)
        {
            update(progress);
        }
    }

    private static string Join(string relative, string name) => relative.Length == 0 ? name : relative + "/" + name;

    private sealed record PendingFile(string Path, string Hash, long Size, IReadOnlyList<CodeChunk> Chunks, ProjectFile? Existing);
}
