using GeminiCodingAgent.Domain.Common;
using GeminiCodingAgent.Domain.Enums;

namespace GeminiCodingAgent.Domain.Entities;

/// <summary>Audit record of every tool attempt, including blocked and rejected ones.</summary>
public sealed class ToolExecutionLog : Entity
{
    private ToolExecutionLog()
    {
    }

    public ToolExecutionLog(
        Guid userId, Guid workspaceId, Guid? runId, string toolName, string arguments,
        ToolOutcome outcome, string? message, long durationMs, DateTime createdAtUtc)
    {
        UserId = userId;
        WorkspaceId = workspaceId;
        RunId = runId;
        ToolName = toolName;
        Arguments = arguments;
        Outcome = outcome;
        Message = message;
        DurationMs = durationMs;
        CreatedAt = createdAtUtc;
    }

    public Guid UserId { get; private set; }

    public Guid WorkspaceId { get; private set; }

    public Guid? RunId { get; private set; }

    public string ToolName { get; private set; } = string.Empty;

    public string Arguments { get; private set; } = "{}";

    public ToolOutcome Outcome { get; private set; }

    public string? Message { get; private set; }

    public long DurationMs { get; private set; }

    public DateTime CreatedAt { get; private set; }
}
