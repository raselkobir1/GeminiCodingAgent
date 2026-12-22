using System.Collections.Concurrent;
using GeminiCodingAgent.Application.Features.Agent.Tools;
using GeminiCodingAgent.Application.Interfaces.FileSystem;
using GeminiCodingAgent.Application.Interfaces.Persistence;
using GeminiCodingAgent.Domain.Entities;

namespace GeminiCodingAgent.McpServer;

/// <summary>The one workspace this server process serves. There is no database here.</summary>
internal sealed class SingleWorkspaceRepository(Workspace workspace) : IWorkspaceRepository
{
    public Task<Workspace?> GetForUserAsync(Guid id, Guid userId, CancellationToken cancellationToken) =>
        Task.FromResult(id == workspace.Id && userId == workspace.UserId ? workspace : null);

    public Task<IReadOnlyList<Workspace>> ListForUserAsync(Guid userId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Workspace>>(userId == workspace.UserId ? [workspace] : []);

    public void Add(Workspace workspace) => throw new NotSupportedException();

    public void Remove(Workspace workspace) => throw new NotSupportedException();
}

internal sealed class NoDatabase : IUnitOfWork
{
    public Task<int> SaveChangesAsync(CancellationToken cancellationToken) => Task.FromResult(0);
}

/// <summary>
/// Change sets for writes made through this server (only with --allow-writes). They are kept in memory for the
/// stale-write checks and are not undoable; inside the app, writes never go through the server.
/// </summary>
internal sealed class InMemoryChangeSets : IFileChangeSetRepository, ISnapshotStore, IRunDiffSource
{
    private readonly ConcurrentDictionary<Guid, FileChangeSet> _sets = new();
    private readonly ConcurrentDictionary<string, byte[]> _snapshots = new(StringComparer.Ordinal);

    public Task<FileChangeSet?> GetForRunAsync(Guid runId, CancellationToken cancellationToken) =>
        Task.FromResult(_sets.Values.FirstOrDefault(s => s.RunId == runId));

    public Task<FileChangeSet?> GetForUserAsync(Guid id, Guid userId, CancellationToken cancellationToken) =>
        Task.FromResult(_sets.TryGetValue(id, out var set) && set.UserId == userId ? set : null);

    public void Add(FileChangeSet changeSet) => _sets[changeSet.Id] = changeSet;

    public void AddChange(FileChange change)
    {
        if (_sets.TryGetValue(change.ChangeSetId, out var set) && !set.Changes.Contains(change))
        {
            set.Changes.Add(change);
        }
    }

    public Task<string> SaveAsync(Guid changeSetId, Guid changeId, ReadOnlyMemory<byte> content, CancellationToken cancellationToken)
    {
        var key = $"{changeSetId:N}/{changeId:N}";
        _snapshots[key] = content.ToArray();
        return Task.FromResult(key);
    }

    public Task<byte[]> ReadAsync(string relativePath, CancellationToken cancellationToken) =>
        Task.FromResult(_snapshots.TryGetValue(relativePath, out var bytes) ? bytes : throw new FileNotFoundException(relativePath));

    public Task<string?> GetRunDiffAsync(Guid runId, Workspace workspace, CancellationToken ct) => Task.FromResult<string?>(null);
}
