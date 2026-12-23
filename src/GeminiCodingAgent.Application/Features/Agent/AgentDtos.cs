using System.Text.Json;
using GeminiCodingAgent.Domain.Entities;

namespace GeminiCodingAgent.Application.Features.Agent;

/// <summary>
/// <paramref name="Mode"/>: "default" or "deep" (the stronger model).
/// <paramref name="Profile"/>: "general" (default), "reviewer" (read-only) or "tester".
/// </summary>
public sealed record CreateAgentTaskRequest(Guid WorkspaceId, string Task, string? Mode = null, string? Profile = null);

public sealed record AgentRunDto(
    Guid Id,
    Guid WorkspaceId,
    string Task,
    string Model,
    string Profile,
    string Status,
    int Iterations,
    long InputTokens,
    long OutputTokens,
    decimal? CostUsd,
    string? Error,
    Guid? ChangeSetId,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    DateTime? CompletedAt)
{
    /// <summary>The agent's checklist (update_plan), empty when it has none.</summary>
    public IReadOnlyList<Tools.PlanItemDto> Plan { get; init; } = [];
}

public sealed record AgentStepDto(
    int Sequence,
    string Kind,
    string? Text,
    string? ToolCallId,
    string? ToolName,
    string? Outcome,
    JsonElement? Data,
    DateTime CreatedAt);

public sealed record ApprovalDto(
    Guid Id,
    Guid RunId,
    string ToolName,
    string Summary,
    string? Preview,
    JsonElement Arguments,
    string Status,
    string? Reason,
    DateTime CreatedAt,
    DateTime ExpiresAt,
    DateTime? DecidedAt);

public sealed record RejectApprovalRequest(string? Reason);

public static class AgentMapping
{
    public static AgentRunDto ToDto(AgentRun run, Guid? changeSetId) => new(
        run.Id,
        run.WorkspaceId,
        run.Task,
        run.Model,
        run.Profile,
        AgentNames.Of(run.Status),
        run.Iterations,
        run.InputTokens,
        run.OutputTokens,
        run.CostUsd,
        run.Error,
        changeSetId,
        run.CreatedAt,
        run.UpdatedAt,
        run.CompletedAt)
    {
        Plan = Tools.PlanToolProvider.Parse(run.Plan),
    };

    public static AgentStepDto ToDto(AgentStep step) => new(
        step.Sequence,
        AgentNames.Of(step.Kind),
        step.Text,
        step.ToolCallId,
        step.ToolName,
        step.Outcome is null ? null : AgentNames.Of(step.Outcome.Value),
        Parse(step.Data),
        step.CreatedAt);

    public static ApprovalDto ToDto(ToolApproval approval) => new(
        approval.Id,
        approval.RunId,
        approval.ToolName,
        approval.Summary,
        approval.Preview,
        Parse(approval.Arguments) ?? default,
        AgentNames.Of(approval.Status),
        approval.Reason,
        approval.CreatedAt,
        approval.ExpiresAt,
        approval.DecidedAt);

    private static JsonElement? Parse(string? json)
    {
        if (string.IsNullOrEmpty(json))
        {
            return null;
        }

        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
