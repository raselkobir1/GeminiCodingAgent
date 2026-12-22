using GeminiCodingAgent.Application.Features.Agent.Tools;
using GeminiCodingAgent.Application.Common;
using GeminiCodingAgent.Application.Features.Workspaces;
using GeminiCodingAgent.Application.Interfaces.FileSystem;
using GeminiCodingAgent.Application.Interfaces.Persistence;
using GeminiCodingAgent.Application.Security;
using GeminiCodingAgent.Domain.Entities;
using GeminiCodingAgent.Domain.Enums;

namespace GeminiCodingAgent.Application.Features.Agent;

public sealed record FileChangeDto(string Path, string Operation, bool Reverted, string State, string? Diff, int Added, int Removed);

public sealed record ChangeSetDto(Guid Id, Guid RunId, Guid WorkspaceId, string Status, DateTime CreatedAt, DateTime? RevertedAt, IReadOnlyList<FileChangeDto> Files);

public sealed record RevertConflictDto(string Path, string Reason);

public sealed record RevertResultDto(ChangeSetDto ChangeSet, IReadOnlyList<string> Reverted, IReadOnlyList<RevertConflictDto> Conflicts);

/// <summary>
/// Shows and undoes the files changed by a run (spec §6.3.4). A file is only restored if it is still
/// exactly what the agent wrote; files changed since are reported as conflicts and left alone.
/// </summary>
public sealed class ChangeSetManager(
    IFileChangeSetRepository changeSets,
    IAgentRunRepository runs,
    WorkspaceManager workspaces,
    IFileSystem fileSystem,
    ISnapshotStore snapshots,
    PathGuard guard,
    IUnitOfWork unitOfWork,
    TimeProvider time) : IRunDiffSource
{
    public async Task<ChangeSetDto> GetAsync(Guid userId, Guid id, CancellationToken ct)
    {
        var set = await changeSets.GetForUserAsync(id, userId, ct) ?? throw new NotFoundException("Change set");
        var workspace = await workspaces.GetOwnedAsync(userId, set.WorkspaceId, ct);
        return await ToDtoAsync(set, workspace, ct);
    }

    public async Task<RevertResultDto> RevertAsync(Guid userId, Guid id, CancellationToken ct)
    {
        var set = await changeSets.GetForUserAsync(id, userId, ct) ?? throw new NotFoundException("Change set");
        var run = await runs.GetAsync(set.RunId, ct);
        if (run is { IsFinished: false })
        {
            throw new ConflictException("The run is still active. Cancel it or let it finish before undoing its changes.");
        }

        var workspace = await workspaces.GetOwnedAsync(userId, set.WorkspaceId, ct);
        var reverted = new List<string>();
        var conflicts = new List<RevertConflictDto>();
        var now = time.GetUtcNow().UtcDateTime;

        foreach (var change in set.Changes.Where(c => !c.Reverted).OrderByDescending(c => c.CreatedAt))
        {
            var conflict = await RevertOneAsync(workspace, change, ct);
            if (conflict is null)
            {
                change.MarkReverted(now);
                reverted.Add(change.Path);
            }
            else
            {
                conflicts.Add(new RevertConflictDto(change.Path, conflict));
            }
        }

        if (reverted.Count == 0 && conflicts.Count == 0)
        {
            throw new ConflictException("These changes were already undone.");
        }

        set.MarkReverted(set.Changes.All(c => c.Reverted), now);
        await unitOfWork.SaveChangesAsync(ct);
        return new RevertResultDto(await ToDtoAsync(set, workspace, ct), reverted, conflicts);
    }

    /// <summary>Restores one file. Returns a conflict reason, or null when restored.</summary>
    private async Task<string?> RevertOneAsync(Workspace workspace, FileChange change, CancellationToken ct)
    {
        ResolvedPath target;
        try
        {
            target = guard.Resolve(workspace.RootPath, workspace.ExcludedDirectories, change.Path, PathAccess.ReadFile);
        }
        catch (PathAccessDeniedException ex)
        {
            return ex.Message;
        }

        var current = await CurrentShaAsync(target.FullPath, ct);
        if (change.AfterSha256 is null || !string.Equals(current, change.AfterSha256, StringComparison.Ordinal))
        {
            return current is null
                ? "The file no longer exists."
                : "The file was changed after the agent wrote it.";
        }

        if (change.Operation == FileChangeOperation.Create)
        {
            fileSystem.DeleteFile(target.FullPath);
        }
        else
        {
            var original = await snapshots.ReadAsync(change.SnapshotPath!, ct);
            await fileSystem.WriteAtomicAsync(target.FullPath, original, ct);
        }

        return null;
    }

    /// <summary>
    /// The combined diff of the files a run has changed and not undone, or null when there are none.
    /// Shown before a command runs, because the command will build or run this code (spec §13.4).
    /// </summary>
    public async Task<string?> GetRunDiffAsync(Guid runId, Workspace workspace, CancellationToken ct)
    {
        var set = await changeSets.GetForRunAsync(runId, ct);
        if (set is null)
        {
            return null;
        }

        var diffs = new List<string>();
        foreach (var change in set.Changes.Where(c => !c.Reverted).OrderBy(c => c.CreatedAt))
        {
            if ((await DescribeAsync(workspace, change, ct)).Diff is { Length: > 0 } diff)
            {
                diffs.Add(diff);
            }
        }

        return diffs.Count == 0 ? null : string.Concat(diffs);
    }

    private async Task<ChangeSetDto> ToDtoAsync(FileChangeSet set, Workspace workspace, CancellationToken ct)
    {
        var files = new List<FileChangeDto>();
        foreach (var change in set.Changes.OrderBy(c => c.CreatedAt))
        {
            files.Add(await DescribeAsync(workspace, change, ct));
        }

        return new ChangeSetDto(set.Id, set.RunId, set.WorkspaceId, AgentNames.Of(set.Status), set.CreatedAt, set.RevertedAt, files);
    }

    /// <summary>The diff between the original and what is on disk now (when it is still the agent's version).</summary>
    private async Task<FileChangeDto> DescribeAsync(Workspace workspace, FileChange change, CancellationToken ct)
    {
        var operation = AgentNames.Of(change.Operation);
        if (change.Reverted)
        {
            return new FileChangeDto(change.Path, operation, true, "reverted", null, 0, 0);
        }

        ResolvedPath target;
        try
        {
            target = guard.Resolve(workspace.RootPath, workspace.ExcludedDirectories, change.Path, PathAccess.ReadFile);
        }
        catch (PathAccessDeniedException)
        {
            return new FileChangeDto(change.Path, operation, false, "unavailable", null, 0, 0);
        }

        byte[]? currentBytes = fileSystem.FileExists(target.FullPath) ? await fileSystem.ReadAllBytesAsync(target.FullPath, ct) : null;
        var currentSha = currentBytes is null ? null : TextFileDecoder.Sha256(currentBytes);
        var state = currentSha is null ? "missing" : currentSha == change.AfterSha256 ? "applied" : "modified-since";

        var before = change.SnapshotPath is null ? null : TextFileDecoder.Decode(await snapshots.ReadAsync(change.SnapshotPath, ct));
        var after = currentBytes is null ? null : TextFileDecoder.Decode(currentBytes);
        var diff = TextDiff.Unified(before, after, change.Path);
        return new FileChangeDto(change.Path, operation, false, state, diff.Unified, diff.Added, diff.Removed);
    }

    private async Task<string?> CurrentShaAsync(string fullPath, CancellationToken ct) =>
        fileSystem.FileExists(fullPath) ? TextFileDecoder.Sha256(await fileSystem.ReadAllBytesAsync(fullPath, ct)) : null;
}
