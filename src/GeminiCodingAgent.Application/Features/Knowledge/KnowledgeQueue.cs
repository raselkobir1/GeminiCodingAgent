using System.Collections.Concurrent;
using System.Threading.Channels;

namespace GeminiCodingAgent.Application.Features.Knowledge;

public abstract record KnowledgeJob(Guid UserId);

public sealed record IndexWorkspaceJob(Guid UserId, Guid WorkspaceId) : KnowledgeJob(UserId);

public sealed record SummarizeConversationJob(Guid UserId, Guid ConversationId) : KnowledgeJob(UserId);

/// <summary>Background work for project memory: indexing workspaces and summarizing conversations.</summary>
public sealed class KnowledgeQueue
{
    private readonly Channel<KnowledgeJob> _channel = Channel.CreateUnbounded<KnowledgeJob>();
    private readonly ConcurrentDictionary<Guid, byte> _pendingSummaries = new();

    public ChannelReader<KnowledgeJob> Reader => _channel.Reader;

    public void Enqueue(IndexWorkspaceJob job) => _channel.Writer.TryWrite(job);

    /// <summary>Queues a summary unless one is already waiting for this conversation.</summary>
    public void Enqueue(SummarizeConversationJob job)
    {
        if (_pendingSummaries.TryAdd(job.ConversationId, 0))
        {
            _channel.Writer.TryWrite(job);
        }
    }

    /// <summary>Called by the worker when it takes a summary job.</summary>
    public void Taken(SummarizeConversationJob job) => _pendingSummaries.TryRemove(job.ConversationId, out _);
}

public enum IndexState
{
    NotIndexed,
    Queued,
    Running,
    Completed,
    Failed,
}

/// <summary>Live progress of indexing, per workspace (in memory; the index itself is in the database).</summary>
public sealed class IndexJobTracker
{
    private readonly ConcurrentDictionary<Guid, IndexProgress> _jobs = new();

    /// <summary>Marks the workspace as queued. False if it is already queued or running.</summary>
    public bool TryQueue(Guid workspaceId, DateTime nowUtc)
    {
        var queued = new IndexProgress { State = IndexState.Queued, QueuedAt = nowUtc };
        while (true)
        {
            if (_jobs.TryGetValue(workspaceId, out var current))
            {
                if (current.State is IndexState.Queued or IndexState.Running)
                {
                    return false;
                }

                if (_jobs.TryUpdate(workspaceId, queued, current))
                {
                    return true;
                }
            }
            else if (_jobs.TryAdd(workspaceId, queued))
            {
                return true;
            }
        }
    }

    public IndexProgress? Get(Guid workspaceId) => _jobs.TryGetValue(workspaceId, out var p) ? p.Snapshot() : null;

    /// <summary>The live object the indexer updates.</summary>
    public IndexProgress Start(Guid workspaceId, DateTime nowUtc)
    {
        var progress = _jobs.GetOrAdd(workspaceId, _ => new IndexProgress());
        lock (progress)
        {
            progress.State = IndexState.Running;
            progress.StartedAt = nowUtc;
            progress.FinishedAt = null;
            progress.Error = null;
            progress.FilesScanned = progress.FilesIndexed = progress.FilesRemoved = progress.FilesSkipped = progress.ChunksEmbedded = 0;
            progress.Truncated = false;
        }

        return progress;
    }

    public void Finish(Guid workspaceId, DateTime nowUtc, string? error)
    {
        if (_jobs.TryGetValue(workspaceId, out var progress))
        {
            lock (progress)
            {
                progress.State = error is null ? IndexState.Completed : IndexState.Failed;
                progress.Error = error;
                progress.FinishedAt = nowUtc;
            }
        }
    }

    public void Forget(Guid workspaceId) => _jobs.TryRemove(workspaceId, out _);
}

public sealed class IndexProgress
{
    public IndexState State { get; set; } = IndexState.NotIndexed;

    public DateTime? QueuedAt { get; set; }

    public DateTime? StartedAt { get; set; }

    public DateTime? FinishedAt { get; set; }

    public string? Error { get; set; }

    public int FilesScanned { get; set; }

    public int FilesIndexed { get; set; }

    public int FilesRemoved { get; set; }

    public int FilesSkipped { get; set; }

    public int ChunksEmbedded { get; set; }

    /// <summary>More files than <c>Knowledge:MaxFilesPerWorkspace</c>: only the first ones were indexed.</summary>
    public bool Truncated { get; set; }

    public IndexProgress Snapshot()
    {
        lock (this)
        {
            return (IndexProgress)MemberwiseClone();
        }
    }
}
