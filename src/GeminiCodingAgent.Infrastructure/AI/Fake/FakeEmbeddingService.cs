using System.Text.RegularExpressions;
using GeminiCodingAgent.Application.Interfaces.AI;
using GeminiCodingAgent.Application.Options;
using GeminiCodingAgent.Infrastructure.AI.Gemini;
using Microsoft.Extensions.Options;

namespace GeminiCodingAgent.Infrastructure.AI.Fake;

/// <summary>
/// Offline embeddings for tests and running without a key: a bag of words hashed into 768 dimensions.
/// Texts that share words get similar vectors, which is enough to test search end to end.
/// </summary>
internal sealed partial class FakeEmbeddingService(IOptions<AIOptions> ai) : IEmbeddingService
{
    public string Model => "fake-" + ai.Value.Models.Embedding;

    public int Dimensions => KnowledgeOptions.Dimensions;

    public Task<EmbeddingResult> EmbedAsync(IReadOnlyList<EmbeddingInput> inputs, EmbeddingPurpose purpose, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var vectors = inputs.Select(i => Embed(i.Text, Dimensions)).ToList();
        return Task.FromResult(new EmbeddingResult(vectors, Model, inputs.Sum(i => i.Text.Length) / 4));
    }

    internal static float[] Embed(string text, int dimensions)
    {
        var vector = new float[dimensions];
        foreach (var word in Words(text))
        {
            vector[Fnv1a(word) % (uint)dimensions] += 1f;
        }

        return GeminiEmbeddingService.Normalize(vector);
    }

    private static uint Fnv1a(string word)
    {
        var hash = 2166136261u;
        foreach (var c in word)
        {
            hash = (hash ^ c) * 16777619u;
        }

        return hash;
    }

    /// <summary>Lower-case words, with camelCase and PascalCase split ("PlaceOrderAsync" gives place, order, async).</summary>
    internal static IEnumerable<string> Words(string text) =>
        WordPattern().Matches(CamelBoundary().Replace(text, " "))
            .Select(m => m.Value.ToLowerInvariant())
            .Where(w => w.Length > 2);

    [GeneratedRegex("[A-Za-z0-9]+")]
    private static partial Regex WordPattern();

    [GeneratedRegex("(?<=[a-z0-9])(?=[A-Z])")]
    private static partial Regex CamelBoundary();
}
