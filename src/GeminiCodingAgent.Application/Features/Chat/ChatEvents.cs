namespace GeminiCodingAgent.Application.Features.Chat;

/// <summary>
/// <paramref name="ContextConversationIds"/>: earlier conversations whose summaries are added as background (Phase 6).
/// <paramref name="Mode"/>: "default" or "deep" (the stronger model, Phase 7).
/// </summary>
public sealed record SendMessageRequest(
    string Content, IReadOnlyList<Guid>? AttachmentIds = null, IReadOnlyList<Guid>? ContextConversationIds = null, string? Mode = null);

/// <summary>Events streamed to the client while the assistant answers.</summary>
public abstract record ChatStreamEvent;

public sealed record MessageStartedEvent(
    Guid ConversationId,
    Guid UserMessageId,
    Guid AssistantMessageId,
    string Model,
    string ConversationTitle) : ChatStreamEvent;

public sealed record TextDeltaEvent(string Text) : ChatStreamEvent;

public sealed record UsageEvent(
    int InputTokens,
    int OutputTokens,
    int ThinkingTokens,
    int TotalTokens,
    decimal? EstimatedCostUsd) : ChatStreamEvent;

public sealed record MessageCompletedEvent(Guid AssistantMessageId, string Status, string? FinishReason) : ChatStreamEvent;

public sealed record ChatErrorEvent(string Message) : ChatStreamEvent;
