namespace GeminiCodingAgent.Application.Interfaces.AI;

/// <summary>What the text is for. Gemini Embedding 2 takes the task as a prefix in the text (not a task_type field).</summary>
public enum EmbeddingPurpose
{
    /// <summary>A piece of code or a summary that will be searched.</summary>
    Document,

    /// <summary>A search question.</summary>
    Query,
}

/// <summary>One text to embed. <see cref="Title"/> (for example a file path) helps document embeddings.</summary>
public sealed record EmbeddingInput(string Text, string? Title = null);

/// <summary>One unit-length vector per input, in input order.</summary>
public sealed record EmbeddingResult(IReadOnlyList<float[]> Vectors, string Model, int InputTokens);

/// <summary>Provider-neutral embeddings (spec §7.3). The model and dimensions come from configuration.</summary>
public interface IEmbeddingService
{
    string Model { get; }

    int Dimensions { get; }

    Task<EmbeddingResult> EmbedAsync(IReadOnlyList<EmbeddingInput> inputs, EmbeddingPurpose purpose, CancellationToken cancellationToken);
}
