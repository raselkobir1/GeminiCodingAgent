using GeminiCodingAgent.Domain.Common;

namespace GeminiCodingAgent.Domain.Entities;

/// <summary>Token usage and estimated cost of one AI provider call.</summary>
public sealed class AIUsageRecord : Entity
{
    private AIUsageRecord()
    {
    }

    public AIUsageRecord(
        Guid userId,
        Guid? conversationId,
        Guid? messageId,
        string model,
        string operation,
        int inputTokens,
        int outputTokens,
        int thinkingTokens,
        int cachedTokens,
        int totalTokens,
        decimal? estimatedCostUsd,
        long latencyMs,
        DateTime createdAtUtc)
    {
        UserId = userId;
        ConversationId = conversationId;
        MessageId = messageId;
        Model = model;
        Operation = operation;
        InputTokens = inputTokens;
        OutputTokens = outputTokens;
        ThinkingTokens = thinkingTokens;
        CachedTokens = cachedTokens;
        TotalTokens = totalTokens;
        EstimatedCostUsd = estimatedCostUsd;
        LatencyMs = latencyMs;
        CreatedAt = createdAtUtc;
    }

    public Guid UserId { get; private set; }

    public Guid? ConversationId { get; private set; }

    public Guid? MessageId { get; private set; }

    /// <summary>The agent run that made the call, for agent usage.</summary>
    public Guid? AgentRunId { get; init; }

    public string Model { get; private set; } = string.Empty;

    /// <summary>What the call was for, e.g. "chat".</summary>
    public string Operation { get; private set; } = string.Empty;

    public int InputTokens { get; private set; }

    public int OutputTokens { get; private set; }

    public int ThinkingTokens { get; private set; }

    public int CachedTokens { get; private set; }

    public int TotalTokens { get; private set; }

    /// <summary>Null when no price is configured for the model.</summary>
    public decimal? EstimatedCostUsd { get; private set; }

    public long LatencyMs { get; private set; }

    public DateTime CreatedAt { get; private set; }
}
