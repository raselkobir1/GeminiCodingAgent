using System.Text.Json;
using GeminiCodingAgent.Application.Common;
using GeminiCodingAgent.Application.Features.Agent.Runtime;
using GeminiCodingAgent.Application.Interfaces.Persistence;
using GeminiCodingAgent.Domain.Enums;

namespace GeminiCodingAgent.Application.Features.Agent;

/// <summary>Startup recovery and approval expiry, called by the background worker.</summary>
public sealed class AgentMaintenance(
    IAgentRunRepository runs,
    IToolApprovalRepository approvals,
    AgentStepRecorder recorder,
    TimeProvider time)
{
    /// <summary>
    /// After a restart: runs that were running go back to the queue. Returns every run that should be queued.
    /// An approved call that had started is reported to the model as interrupted, never repeated.
    /// </summary>
    public async Task<IReadOnlyList<Guid>> RecoverAsync(CancellationToken ct)
    {
        var ids = await runs.ListUnfinishedWorkAsync(ct);
        foreach (var id in ids)
        {
            var run = await runs.GetAsync(id, ct);
            if (run?.Status == AgentRunStatus.Running)
            {
                run.MarkQueued(time.GetUtcNow().UtcDateTime);
                recorder.AddStatus(run, "Resumed after the application restarted.");
            }
        }

        await recorder.SaveAsync(ct);
        return ids;
    }

    /// <summary>Expires approvals that waited too long and cancels their runs. Returns how many expired.</summary>
    public async Task<int> ExpireApprovalsAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var expired = await approvals.ListExpiredPendingAsync(now, ct);
        foreach (var approval in expired)
        {
            approval.Expire(now);
            var run = await runs.GetAsync(approval.RunId, ct);
            if (run is { IsFinished: false })
            {
                recorder.Add(
                    run,
                    AgentStepKind.ApprovalDecided,
                    data: JsonSerializer.Serialize(new { approvalId = approval.Id, decision = "expired", reason = (string?)null }),
                    toolCallId: approval.ToolCallId,
                    toolName: approval.ToolName);
                run.Finish(AgentRunStatus.Cancelled, "The approval request expired.", now);
                recorder.AddStatus(run, run.Error);
            }
        }

        if (expired.Count > 0)
        {
            try
            {
                await recorder.SaveAsync(ct);
            }
            catch (ConflictException)
            {
                // Decided by the user at the same moment; the next sweep sees the new state.
                recorder.DiscardUnsaved();
                return 0;
            }
        }

        return expired.Count;
    }
}
