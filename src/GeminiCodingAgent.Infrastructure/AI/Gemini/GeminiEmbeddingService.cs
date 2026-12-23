using System.Net.Mime;
using System.Text;
using System.Text.Json.Nodes;
using GeminiCodingAgent.Application.Common;
using GeminiCodingAgent.Application.Interfaces.AI;
using GeminiCodingAgent.Application.Options;
using GeminiCodingAgent.Infrastructure.Options;
using Microsoft.Extensions.Options;

namespace GeminiCodingAgent.Infrastructure.AI.Gemini;

/// <summary>
/// Gemini embeddings via batchEmbedContents: one request entry per text gives one vector per text.
/// Gemini Embedding 2 has no task_type field: the task goes into the text as a prefix
/// ("title: … | text: …" for documents, "task: code retrieval | query: …" for searches).
/// </summary>
internal sealed class GeminiEmbeddingService(HttpClient http, IOptions<GeminiOptions> gemini, IOptions<AIOptions> ai) : IEmbeddingService
{
    /// <summary>Gemini Embedding 2 accepts up to 8,192 tokens per input; stay well below.</summary>
    private const int MaxInputChars = 24_000;

    public string Model => ai.Value.Models.Embedding;

    public int Dimensions => KnowledgeOptions.Dimensions;

    public async Task<EmbeddingResult> EmbedAsync(IReadOnlyList<EmbeddingInput> inputs, EmbeddingPurpose purpose, CancellationToken cancellationToken)
    {
        if (inputs.Count == 0)
        {
            return new EmbeddingResult([], Model, 0);
        }

        var apiKey = gemini.Value.ApiKey;
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new AIProviderException(
                "The Gemini API key is not configured. Set it with: " +
                "dotnet user-secrets set \"Gemini:ApiKey\" \"<key>\" --id gemini-coding-agent");
        }

        var texts = inputs.Select(i => Format(i, purpose)).ToList();
        var body = BuildBody(Model, texts, Dimensions);
        using var message = new HttpRequestMessage(HttpMethod.Post, $"models/{Uri.EscapeDataString(Model)}:batchEmbedContents")
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, MediaTypeNames.Application.Json),
        };
        message.Headers.Add(GeminiChatService.ApiKeyHeader, apiKey);

        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(message, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TimeoutException or OperationCanceledException
            or Polly.Timeout.TimeoutRejectedException or Polly.CircuitBreaker.BrokenCircuitException)
        {
            throw new AIProviderException("Could not reach the Gemini API for embeddings.", null, ex);
        }

        using (response)
        {
            var text = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                var status = (int)response.StatusCode;
                string? detail = null;
                try
                {
                    detail = (string?)JsonNode.Parse(text)?["error"]?["message"];
                }
                catch (System.Text.Json.JsonException)
                {
                    // Not JSON.
                }

                throw new AIProviderException($"Gemini embeddings failed (HTTP {status}){(detail is null ? "." : ": " + detail)}", status);
            }

            var vectors = ParseVectors(text, Dimensions);
            if (vectors.Count != inputs.Count)
            {
                throw new AIProviderException($"Gemini returned {vectors.Count} embeddings for {inputs.Count} texts.");
            }

            // batchEmbedContents does not report tokens: estimate about 4 characters per token.
            var tokens = texts.Sum(t => t.Length) / 4;
            return new EmbeddingResult(vectors, Model, tokens);
        }
    }

    internal static string Format(EmbeddingInput input, EmbeddingPurpose purpose)
    {
        var text = input.Text.Length > MaxInputChars ? input.Text[..MaxInputChars] : input.Text;
        return purpose == EmbeddingPurpose.Query
            ? $"task: code retrieval | query: {text}"
            : $"title: {(string.IsNullOrWhiteSpace(input.Title) ? "none" : input.Title)} | text: {text}";
    }

    internal static JsonObject BuildBody(string model, IReadOnlyList<string> texts, int dimensions) => new()
    {
        ["requests"] = new JsonArray([.. texts.Select(t => (JsonNode)new JsonObject
        {
            ["model"] = "models/" + model,
            ["content"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = t }) },
            ["outputDimensionality"] = dimensions,
        })]),
    };

    /// <summary>Reads "embeddings[].values"; vectors are normalized to unit length (cosine search).</summary>
    internal static List<float[]> ParseVectors(string json, int dimensions)
    {
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(json);
        }
        catch (System.Text.Json.JsonException ex)
        {
            throw new AIProviderException("Gemini sent an embedding response that is not valid JSON.", null, ex);
        }

        var items = root?["embeddings"] as JsonArray ?? throw new AIProviderException("Gemini sent an embedding response without embeddings.");
        var vectors = new List<float[]>(items.Count);
        foreach (var item in items)
        {
            var values = item?["values"] as JsonArray ?? throw new AIProviderException("Gemini sent an embedding without values.");
            if (values.Count != dimensions)
            {
                throw new AIProviderException($"Gemini sent an embedding with {values.Count} dimensions; {dimensions} were requested.");
            }

            vectors.Add(Normalize([.. values.Select(v => (float)v!.GetValue<double>())]));
        }

        return vectors;
    }

    internal static float[] Normalize(float[] vector)
    {
        var length = Math.Sqrt(vector.Sum(v => (double)v * v));
        if (length > 0)
        {
            for (var i = 0; i < vector.Length; i++)
            {
                vector[i] = (float)(vector[i] / length);
            }
        }

        return vector;
    }
}
