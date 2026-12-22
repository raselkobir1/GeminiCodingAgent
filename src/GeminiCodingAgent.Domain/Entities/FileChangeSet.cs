using GeminiCodingAgent.Domain.Common;
using GeminiCodingAgent.Domain.Enums;

namespace GeminiCodingAgent.Domain.Entities;

/// <summary>All file changes made by one agent run, so they can be reviewed and undone together.</summary>
public sealed class FileChangeSet : Entity
{
    private FileChangeSet()
    {
    }

    public FileChangeSet(Guid runId, Guid userId, Guid workspaceId, DateTime nowUtc)
    {
        RunId = runId;
        UserId = userId;
        WorkspaceId = workspaceId;
        Status = ChangeSetStatus.Applied;
        CreatedAt = nowUtc;
    }

    public Guid RunId { get; private set; }

    public Guid UserId { get; private set; }

    public Guid WorkspaceId { get; private set; }

    public ChangeSetStatus Status { get; private set; }

    public DateTime CreatedAt { get; private set; }

    public DateTime? RevertedAt { get; private set; }

    public List<FileChange> Changes { get; private set; } = [];

    public void MarkReverted(bool complete, DateTime nowUtc)
    {
        Status = complete ? ChangeSetStatus.Reverted : ChangeSetStatus.PartiallyReverted;
        RevertedAt = nowUtc;
    }
}

/// <summary>
/// One file changed by a run. The first change records the original (hash and snapshot);
/// later changes to the same file only move <see cref="AfterSha256"/>.
/// </summary>
public sealed class FileChange : Entity
{
    private FileChange()
    {
    }

    public FileChange(
        Guid changeSetId, string path, FileChangeOperation operation, string? beforeSha256, string? snapshotPath, DateTime nowUtc)
    {
        ChangeSetId = changeSetId;
        Path = path;
        Operation = operation;
        BeforeSha256 = beforeSha256;
        SnapshotPath = snapshotPath;
        CreatedAt = nowUtc;
        UpdatedAt = nowUtc;
    }

    public Guid ChangeSetId { get; private set; }

    /// <summary>Workspace-relative path with '/' separators.</summary>
    public string Path { get; private set; } = string.Empty;

    public FileChangeOperation Operation { get; private set; }

    /// <summary>Hash before the run touched the file; null for files the run created.</summary>
    public string? BeforeSha256 { get; private set; }

    public string? AfterSha256 { get; private set; }

    /// <summary>Where the original content is kept (relative to the data folder); null for created files.</summary>
    public string? SnapshotPath { get; private set; }

    public bool Reverted { get; private set; }

    public DateTime CreatedAt { get; private set; }

    public DateTime UpdatedAt { get; private set; }

    public void RecordWrite(string afterSha256, DateTime nowUtc)
    {
        AfterSha256 = afterSha256;
        UpdatedAt = nowUtc;
    }

    public void MarkReverted(DateTime nowUtc)
    {
        Reverted = true;
        UpdatedAt = nowUtc;
    }
}
