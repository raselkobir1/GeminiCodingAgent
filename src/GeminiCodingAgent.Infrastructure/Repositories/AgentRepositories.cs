using GeminiCodingAgent.Application.Interfaces.Persistence;
using GeminiCodingAgent.Domain.Entities;
using GeminiCodingAgent.Domain.Enums;
using GeminiCodingAgent.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GeminiCodingAgent.Infrastructure.Repositories;

internal sealed class AgentRunRepository(AppDbContext db) : IAgentRunRepository
{
    private static readonly AgentRunStatus[] Active = [AgentRunStatus.Queued, AgentRunStatus.Running, AgentRunStatus.AwaitingApproval];

    public Task<AgentRun?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        db.AgentRuns.FirstOrDefaultAsync(r => r.Id == id, cancellationToken);

    public Task<AgentRun?> GetForUserAsync(Guid id, Guid userId, CancellationToken cancellationToken) =>
        db.AgentRuns.FirstOrDefaultAsync(r => r.Id == id && r.UserId == userId, cancellationToken);

    public async Task<IReadOnlyList<AgentRun>> ListForUserAsync(Guid userId, Guid? workspaceId, int take, CancellationToken cancellationToken) =>
        await db.AgentRuns.AsNoTracking()
            .Where(r => r.UserId == userId && (workspaceId == null || r.WorkspaceId == workspaceId))
            .OrderByDescending(r => r.CreatedAt)
            .Take(take)
            .ToListAsync(cancellationToken);

    public Task<bool> HasActiveRunAsync(Guid workspaceId, CancellationToken cancellationToken) =>
        db.AgentRuns.AnyAsync(r => r.WorkspaceId == workspaceId && Active.Contains(r.Status), cancellationToken);

    public async Task<IReadOnlyList<Guid>> ListUnfinishedWorkAsync(CancellationToken cancellationToken) =>
        await db.AgentRuns
            .Where(r => r.Status == AgentRunStatus.Queued || r.Status == AgentRunStatus.Running)
            .OrderBy(r => r.CreatedAt)
            .Select(r => r.Id)
            .ToListAsync(cancellationToken);

    public void Add(AgentRun run) => db.AgentRuns.Add(run);
}

internal sealed class AgentStepRepository(AppDbContext db) : IAgentStepRepository
{
    public async Task<IReadOnlyList<AgentStep>> ListAsync(Guid runId, int afterSequence, CancellationToken cancellationToken) =>
        await db.AgentSteps.AsNoTracking()
            .Where(s => s.RunId == runId && s.Sequence > afterSequence)
            .OrderBy(s => s.Sequence)
            .ToListAsync(cancellationToken);

    public void Add(AgentStep step) => db.AgentSteps.Add(step);
}

internal sealed class ToolApprovalRepository(AppDbContext db) : IToolApprovalRepository
{
    public Task<ToolApproval?> GetForUserAsync(Guid id, Guid userId, CancellationToken cancellationToken) =>
        db.ToolApprovals.FirstOrDefaultAsync(a => a.Id == id && a.UserId == userId, cancellationToken);

    public Task<ToolApproval?> FindForCallAsync(Guid runId, string toolCallId, CancellationToken cancellationToken) =>
        db.ToolApprovals.FirstOrDefaultAsync(a => a.RunId == runId && a.ToolCallId == toolCallId, cancellationToken);

    public async Task<IReadOnlyList<ToolApproval>> ListPendingForUserAsync(Guid userId, CancellationToken cancellationToken) =>
        await db.ToolApprovals.AsNoTracking()
            .Where(a => a.UserId == userId && a.Status == ApprovalStatus.Pending)
            .OrderBy(a => a.CreatedAt)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<ToolApproval>> ListPendingForRunAsync(Guid runId, CancellationToken cancellationToken) =>
        await db.ToolApprovals.Where(a => a.RunId == runId && a.Status == ApprovalStatus.Pending).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<ToolApproval>> ListExpiredPendingAsync(DateTime nowUtc, CancellationToken cancellationToken) =>
        await db.ToolApprovals.Where(a => a.Status == ApprovalStatus.Pending && a.ExpiresAt < nowUtc).ToListAsync(cancellationToken);

    public void Add(ToolApproval approval) => db.ToolApprovals.Add(approval);
}

internal sealed class ToolExecutionLogRepository(AppDbContext db) : IToolExecutionLogRepository
{
    public void Add(ToolExecutionLog log) => db.ToolExecutionLogs.Add(log);
}

internal sealed class ToolPolicyRepository(AppDbContext db) : IToolPolicyRepository
{
    public async Task<IReadOnlyList<ToolPermissionPolicy>> ListAsync(Guid userId, Guid? workspaceId, CancellationToken cancellationToken) =>
        await db.ToolPermissionPolicies
            .Where(p => p.UserId == userId && (p.WorkspaceId == null || p.WorkspaceId == workspaceId))
            .ToListAsync(cancellationToken);

    public void Add(ToolPermissionPolicy policy) => db.ToolPermissionPolicies.Add(policy);

    public void Remove(ToolPermissionPolicy policy) => db.ToolPermissionPolicies.Remove(policy);
}

internal sealed class FileChangeSetRepository(AppDbContext db) : IFileChangeSetRepository
{
    public Task<FileChangeSet?> GetForRunAsync(Guid runId, CancellationToken cancellationToken) =>
        db.FileChangeSets.Include(s => s.Changes).FirstOrDefaultAsync(s => s.RunId == runId, cancellationToken);

    public Task<FileChangeSet?> GetForUserAsync(Guid id, Guid userId, CancellationToken cancellationToken) =>
        db.FileChangeSets.Include(s => s.Changes).FirstOrDefaultAsync(s => s.Id == id && s.UserId == userId, cancellationToken);

    public void Add(FileChangeSet changeSet) => db.FileChangeSets.Add(changeSet);

    public void AddChange(FileChange change) => db.FileChanges.Add(change);
}
