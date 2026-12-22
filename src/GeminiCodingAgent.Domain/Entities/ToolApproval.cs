using GeminiCodingAgent.Domain.Common;
using GeminiCodingAgent.Domain.Enums;

namespace GeminiCodingAgent.Domain.Entities;

/// <summary>A request for the user to allow one tool call. Decided once; the version column stops double approval.</summary>
public sealed class ToolApproval : Entity
{
    private ToolApproval()
    {
    }

    public ToolApproval(
        Guid runId,
        Guid userId,
        string toolCallId,
        string toolName,
        string arguments,
        string summary,
        string? preview,
        DateTime nowUtc,
        DateTime expiresAtUtc)
    {
        RunId = runId;
        UserId = userId;
        ToolCallId = toolCallId;
        ToolName = toolName;
        Arguments = arguments;
        Summary = summary;
        Preview = preview;
        Status = ApprovalStatus.Pending;
        CreatedAt = nowUtc;
        ExpiresAt = expiresAtUtc;
    }

    public Guid RunId { get; private set; }

    public Guid UserId { get; private set; }

    public string ToolCallId { get; private set; } = string.Empty;

    public string ToolName { get; private set; } = string.Empty;

    /// <summary>The call's arguments (JSON).</summary>
    public string Arguments { get; private set; } = "{}";

    /// <summary>One line describing what will happen.</summary>
    public string Summary { get; private set; } = string.Empty;

    /// <summary>The proposed change as a unified diff, when there is one.</summary>
    public string? Preview { get; private set; }

    public ApprovalStatus Status { get; private set; }

    public string? Reason { get; private set; }

    public DateTime CreatedAt { get; private set; }

    public DateTime ExpiresAt { get; private set; }

    public DateTime? DecidedAt { get; private set; }

    /// <summary>Set just before an approved call runs, so a crash mid-call is never silently repeated.</summary>
    public DateTime? ExecutionStartedAt { get; private set; }

    public uint Version { get; private set; }

    public void Approve(DateTime nowUtc) => Decide(ApprovalStatus.Approved, null, nowUtc);

    public void Reject(string? reason, DateTime nowUtc) => Decide(ApprovalStatus.Rejected, reason, nowUtc);

    public void Expire(DateTime nowUtc) => Decide(ApprovalStatus.Expired, null, nowUtc);

    public void MarkExecutionStarted(DateTime nowUtc)
    {
        if (Status != ApprovalStatus.Approved || ExecutionStartedAt is not null)
        {
            throw new InvalidOperationException("Only an approved call that has not started can be executed.");
        }

        ExecutionStartedAt = nowUtc;
    }

    private void Decide(ApprovalStatus status, string? reason, DateTime nowUtc)
    {
        if (Status != ApprovalStatus.Pending)
        {
            throw new InvalidOperationException($"The approval was already decided ({Status}).");
        }

        Status = status;
        Reason = reason;
        DecidedAt = nowUtc;
    }
}
