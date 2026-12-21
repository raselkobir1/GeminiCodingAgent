namespace GeminiCodingAgent.Application.Interfaces.AI;

public enum AIRole
{
    User,
    Model,
}

/// <summary>
/// One provider-neutral conversation turn. <see cref="ProviderPayload"/> is the provider's raw turn,
/// sent back unchanged when present (needed for thought signatures).
/// </summary>
public sealed record AIMessage(AIRole Role, string Text, string? ProviderPayload = null);

public sealed record AIRequest(
    string Model,
    string? SystemInstruction,
    IReadOnlyList<AIMessage> Messages,
    int? MaxOutputTokens = null);

public sealed record AIUsage(int InputTokens, int OutputTokens, int ThinkingTokens, int CachedTokens, int TotalTokens);

public sealed record AIResponse(string Text, string? ProviderPayload, string? FinishReason, AIUsage? Usage, string Model);

public abstract record AIStreamChunk;

public sealed record AITextDelta(string Text) : AIStreamChunk;

/// <summary>The last chunk of a stream: the full text, the raw provider turn, and usage.</summary>
public sealed record AIStreamCompleted(AIResponse Response) : AIStreamChunk;
