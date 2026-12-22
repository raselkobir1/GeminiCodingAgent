using GeminiCodingAgent.Domain.Common;
using GeminiCodingAgent.Domain.Enums;

namespace GeminiCodingAgent.Domain.Entities;

/// <summary>
/// One persisted step of an agent run, numbered by <see cref="Sequence"/>. The model context is rebuilt
/// from these steps, and they are replayed to clients that reconnect.
/// </summary>
public sealed class AgentStep : Entity
{
    private AgentStep()
    {
    }

    public AgentStep(Guid runId, int sequence, AgentStepKind kind, DateTime createdAtUtc)
    {
        RunId = runId;
        Sequence = sequence;
        Kind = kind;
        CreatedAt = createdAtUtc;
    }

    public Guid RunId { get; private set; }

    public int Sequence { get; private set; }

    public AgentStepKind Kind { get; private set; }

    /// <summary>Task text, visible model text, tool output sent to the model, or a status message.</summary>
    public string? Text { get; init; }

    public string? ToolCallId { get; init; }

    public string? ToolName { get; init; }

    public ToolOutcome? Outcome { get; init; }

    /// <summary>Kind-specific JSON (function calls, arguments, approval, diff, change set).</summary>
    public string? Data { get; init; }

    /// <summary>The provider's raw model turn, sent back unchanged (thought signatures).</summary>
    public string? ProviderPayload { get; init; }

    public DateTime CreatedAt { get; private set; }
}
