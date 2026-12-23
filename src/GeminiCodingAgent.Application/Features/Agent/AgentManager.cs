using GeminiCodingAgent.Application.Common;
using GeminiCodingAgent.Application.Features.Agent.Runtime;
using GeminiCodingAgent.Application.Features.Workspaces;
using GeminiCodingAgent.Application.Interfaces.Persistence;
using GeminiCodingAgent.Application.Options;
using GeminiCodingAgent.Domain.Entities;
using GeminiCodingAgent.Domain.Enums;
using Microsoft.Extensions.Options;

namespace GeminiCodingAgent.Application.Features.Agent;

/// <summary>Starts, lists and cancels agent runs. The work itself happens in the background worker.</summary>
public sealed class AgentManager(
    IAgentRunRepository runs,
    IAgentStepRepository steps,
    IToolApprovalRepository approvals,
    IFileChangeSetRepository changeSets,
    WorkspaceManager workspaces,
    AgentStepRecorder recorder,
    AgentRunQueue queue,
    AgentRunRegistry registry,
    IOptions<AIOptions> aiOptions,
    TimeProvider time)
{
    public async Task<AgentRunDto> CreateAsync(Guid userId, CreateAgentTaskRequest request, CancellationToken ct)
    {
        var task = request.Task?.Trim() ?? string.Empty;
        if (task.Length == 0)
        {
            throw RequestValidationException.For(nameof(request.Task), "Describe the task.");
        }

        if (task.Length > AgentRun.MaxTaskLength)
        {
            throw RequestValidationException.For(nameof(request.Task), $"The task is longer than {AgentRun.MaxTaskLength} characters.");
        }

        var models = aiOptions.Value.Models;
        var model = request.Mode?.Trim().ToLowerInvariant() switch
        {
            null or "" or "default" => models.Default,
            "deep" => models.Deep,
            _ => throw RequestValidationException.For(nameof(request.Mode), "Use 'default' or 'deep'."),
        };

        var profile = AgentProfiles.Normalize(request.Profile);
        var workspace = await workspaces.GetOwnedAsync(userId, request.WorkspaceId, ct);
        if (await runs.HasActiveRunAsync(workspace.Id, ct))
        {
            throw new ConflictException("This workspace already has an active agent run. Finish or cancel it first.");
        }

        var run = new AgentRun(userId, workspace.Id, task, model, Now(), profile);
        runs.Add(run);
        recorder.Add(run, AgentStepKind.Task, text: task);
        recorder.AddStatus(run);
        await recorder.SaveAsync(ct);
        queue.Enqueue(run.Id);
        return AgentMapping.ToDto(run, null);
    }

    public async Task<IReadOnlyList<AgentRunDto>> ListAsync(Guid userId, Guid? workspaceId, CancellationToken ct) =>
        [.. (await runs.ListForUserAsync(userId, workspaceId, 50, ct)).Select(r => AgentMapping.ToDto(r, null))];

    public async Task<AgentRunDto> GetAsync(Guid userId, Guid id, CancellationToken ct)
    {
        var run = await GetOwnedAsync(userId, id, ct);
        var changeSet = await changeSets.GetForRunAsync(run.Id, ct);
        return AgentMapping.ToDto(run, changeSet?.Id);
    }

    public async Task<IReadOnlyList<AgentStepDto>> GetStepsAsync(Guid userId, Guid id, int afterSequence, CancellationToken ct)
    {
        await GetOwnedAsync(userId, id, ct);
        return [.. (await steps.ListAsync(id, afterSequence, ct)).Select(AgentMapping.ToDto)];
    }

    public async Task<AgentRunDto> CancelAsync(Guid userId, Guid id, CancellationToken ct)
    {
        var run = await GetOwnedAsync(userId, id, ct);
        if (run.IsFinished)
        {
            throw new ConflictException("The run has already finished.");
        }

        // A run being worked on stops itself and records the cancellation.
        if (registry.RequestCancel(run.Id))
        {
            return AgentMapping.ToDto(run, null);
        }

        foreach (var pending in await approvals.ListPendingForRunAsync(run.Id, ct))
        {
            pending.Expire(Now());
        }

        run.Finish(AgentRunStatus.Cancelled, "Cancelled by the user.", Now());
        recorder.AddStatus(run, run.Error);
        await recorder.SaveAsync(ct);
        return AgentMapping.ToDto(run, null);
    }

    /// <summary>Checks that the run exists and belongs to the user (used before streaming events).</summary>
    public async Task<AgentRun> GetOwnedAsync(Guid userId, Guid id, CancellationToken ct) =>
        await runs.GetForUserAsync(id, userId, ct) ?? throw new NotFoundException("Agent run");

    private DateTime Now() => time.GetUtcNow().UtcDateTime;
}
