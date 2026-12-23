using GeminiCodingAgent.Domain.Common;
using GeminiCodingAgent.Domain.Enums;

namespace GeminiCodingAgent.Domain.Entities;

/// <summary>One coding task given to the agent. All its state lives in the database, so it can pause and resume.</summary>
public sealed class AgentRun : Entity
{
    public const int MaxTaskLength = 20_000;
    public const int MaxPlanLength = 4000;
    public const int MaxProfileLength = 30;

    private AgentRun()
    {
    }

    public AgentRun(Guid userId, Guid workspaceId, string task, string model, DateTime nowUtc, string profile = "general")
    {
        UserId = userId;
        WorkspaceId = workspaceId;
        Task = task;
        Model = model;
        Profile = profile;
        Status = AgentRunStatus.Queued;
        CreatedAt = nowUtc;
        UpdatedAt = nowUtc;
    }

    public Guid UserId { get; private set; }

    public Guid WorkspaceId { get; private set; }

    public string Task { get; private set; } = string.Empty;

    public string Model { get; private set; } = string.Empty;

    /// <summary>The kind of agent (Phase 7): "general", "reviewer" (read-only) or "tester".</summary>
    public string Profile { get; private set; } = "general";

    /// <summary>The agent's current plan as a Markdown checklist (set with the update_plan tool).</summary>
    public string? Plan { get; private set; }

    public AgentRunStatus Status { get; private set; }

    /// <summary>Number of model calls made so far.</summary>
    public int Iterations { get; private set; }

    public long InputTokens { get; private set; }

    public long OutputTokens { get; private set; }

    public decimal? CostUsd { get; private set; }

    /// <summary>Time spent working (waiting for approval is not counted).</summary>
    public long ActiveMilliseconds { get; private set; }

    public string? Error { get; private set; }

    /// <summary>Sequence number for the next step.</summary>
    public int NextSequence { get; private set; }

    public DateTime CreatedAt { get; private set; }

    public DateTime UpdatedAt { get; private set; }

    public DateTime? CompletedAt { get; private set; }

    /// <summary>Concurrency token (PostgreSQL xmin).</summary>
    public uint Version { get; private set; }

    public bool IsFinished => Status is AgentRunStatus.Completed or AgentRunStatus.Failed
        or AgentRunStatus.Cancelled or AgentRunStatus.TimedOut;

    /// <summary>Queued, running or waiting for approval: blocks other runs in the same workspace.</summary>
    public bool IsActive => !IsFinished;

    public int TakeSequence() => NextSequence++;

    public void MarkRunning(DateTime nowUtc) => SetStatus(AgentRunStatus.Running, nowUtc);

    public void MarkQueued(DateTime nowUtc) => SetStatus(AgentRunStatus.Queued, nowUtc);

    public void MarkAwaitingApproval(DateTime nowUtc) => SetStatus(AgentRunStatus.AwaitingApproval, nowUtc);

    public void Finish(AgentRunStatus status, string? error, DateTime nowUtc)
    {
        if (status is AgentRunStatus.Queued or AgentRunStatus.Running or AgentRunStatus.AwaitingApproval)
        {
            throw new ArgumentOutOfRangeException(nameof(status), "Not a final status.");
        }

        SetStatus(status, nowUtc);
        Error = error;
        CompletedAt = nowUtc;
    }

    public void SetPlan(string plan, DateTime nowUtc)
    {
        var trimmed = (plan ?? string.Empty).Trim();
        Plan = trimmed.Length == 0 ? null : trimmed.Length <= MaxPlanLength ? trimmed : trimmed[..MaxPlanLength];
        UpdatedAt = nowUtc;
    }

    public void AddActiveTime(TimeSpan elapsed) => ActiveMilliseconds += (long)elapsed.TotalMilliseconds;

    public void AddModelCall(int inputTokens, int outputTokens, decimal? costUsd)
    {
        Iterations++;
        InputTokens += inputTokens;
        OutputTokens += outputTokens;
        if (costUsd is { } cost)
        {
            CostUsd = (CostUsd ?? 0) + cost;
        }
    }

    private void SetStatus(AgentRunStatus status, DateTime nowUtc)
    {
        if (IsFinished)
        {
            throw new InvalidOperationException($"The run already finished ({Status}).");
        }

        Status = status;
        UpdatedAt = nowUtc;
    }
}
