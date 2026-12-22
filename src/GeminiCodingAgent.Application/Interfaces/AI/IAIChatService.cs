namespace GeminiCodingAgent.Application.Interfaces.AI;

/// <summary>Provider-neutral chat model. Implementations live in Infrastructure.</summary>
public interface IAIChatService
{
    Task<AIResponse> GetResponseAsync(AIRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// Streams text deltas and ends with exactly one <see cref="AIStreamCompleted"/>.
    /// Throws <see cref="Common.AIProviderException"/> on provider errors.
    /// </summary>
    IAsyncEnumerable<AIStreamChunk> StreamResponseAsync(AIRequest request, CancellationToken cancellationToken);
}
