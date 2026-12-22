using System.Text.Json;
using GeminiCodingAgent.Application.Common;
using GeminiCodingAgent.Application.Features.Agent.Runtime;
using GeminiCodingAgent.Application.Interfaces.Persistence;
using GeminiCodingAgent.Domain.Entities;
using GeminiCodingAgent.Domain.Enums;

namespace GeminiCodingAgent.Application.Features.Agent;

public sealed record PendingApprovalDto(ApprovalDto Approval, Guid WorkspaceId, string Task);

/// <summary>The user's decisions on tool calls. Approving or rejecting puts the run back in the queue.</summary>
public sealed class ApprovalManager(
    IToolApprovalRepository approvals,
    IAgentRunRepository runs,
    AgentStepRecorder recorder,
    AgentRunQueue queue,
    TimeProvider time)
{
    public const int MaxReasonLength = 1000;

    public async Task<IReadOnlyList<PendingApprovalDto>> ListPendingAsync(Guid userId, CancellationToken ct)
    {
        var result = new List<PendingApprovalDto>();
        foreach (var approval in await approvals.ListPendingForUserAsync(userId, ct))
        {
            if (await runs.GetAsync(approval.RunId, ct) is { } run)
            {
                result.Add(new PendingApprovalDto(AgentMapping.ToDto(approval), run.WorkspaceId, run.Task));
            }
        }

        return result;
    }

    public Task<ApprovalDto> ApproveAsync(Guid userId, Guid id, CancellationToken ct) => DecideAsync(userId, id, approve: true, null, ct);

    public Task<ApprovalDto> RejectAsync(Guid userId, Guid id, string? reason, CancellationToken ct)
    {
        reason = reason?.Trim();
        if (reason?.Length > MaxReasonLength)
        {
            throw RequestValidationException.For(nameof(reason), $"Keep the reason under {MaxReasonLength} characters.");
        }

        return DecideAsync(userId, id, approve: false, string.IsNullOrEmpty(reason) ? null : reason, ct);
    }

    private async Task<ApprovalDto> DecideAsync(Guid userId, Guid id, bool approve, string? reason, CancellationToken ct)
    {
        var approval = await approvals.GetForUserAsync(id, userId, ct) ?? throw new NotFoundException("Approval");
        if (approval.Status != ApprovalStatus.Pending)
        {
            throw new ConflictException($"This request was already {AgentNames.Of(approval.Status)}.");
        }

        var run = await runs.GetAsync(approval.RunId, ct) ?? throw new NotFoundException("Agent run");
        if (run.Status != AgentRunStatus.AwaitingApproval)
        {
            throw new ConflictException("The run is not waiting for approval.");
        }

        var now = time.GetUtcNow().UtcDateTime;
        if (approve)
        {
            approval.Approve(now);
        }
        else
        {
            approval.Reject(reason, now);
        }

        recorder.Add(
            run,
            AgentStepKind.ApprovalDecided,
            text: reason,
            data: JsonSerializer.Serialize(new { approvalId = approval.Id, decision = approve ? "approved" : "rejected", reason }),
            toolCallId: approval.ToolCallId,
            toolName: approval.ToolName);
        run.MarkQueued(now);
        recorder.AddStatus(run);

        // The version columns make a second, simultaneous decision fail here with a conflict.
        await recorder.SaveAsync(ct);
        queue.Enqueue(run.Id);
        return AgentMapping.ToDto(approval);
    }
}
