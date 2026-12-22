using System.Text;
using System.Text.Json.Nodes;
using GeminiCodingAgent.Application.Common;
using GeminiCodingAgent.Application.Interfaces.AI;

namespace GeminiCodingAgent.Infrastructure.AI.Gemini;

/// <summary>
/// Collects streamed GenerateContentResponse chunks into one model turn.
/// Rules from the Gemini thought-signature docs: never merge a part that carries a signature
/// with another part, and keep every signature exactly as received.
/// </summary>
internal sealed class GeminiTurnAccumulator
{
    private readonly List<JsonObject> _parts = [];
    private readonly StringBuilder _visibleText = new();
    private JsonObject? _usage;

    public string? FinishReason { get; private set; }

    public string? ModelVersion { get; private set; }

    /// <summary>Adds one chunk and returns the visible (non-thought) text it contains.</summary>
    public string Add(JsonNode chunk)
    {
        if (chunk["error"] is JsonObject error)
        {
            var message = (string?)error["message"] ?? "Unknown error.";
            throw new AIProviderException($"Gemini returned an error: {message}", (int?)error["code"]);
        }

        if (chunk["promptFeedback"]?["blockReason"] is JsonValue blockReason)
        {
            throw new AIProviderException($"Gemini blocked the prompt ({blockReason}).");
        }

        if (chunk["usageMetadata"] is JsonObject usage)
        {
            _usage = usage;
        }

        if ((string?)chunk["modelVersion"] is { Length: > 0 } modelVersion)
        {
            ModelVersion = modelVersion;
        }

        if (chunk["candidates"] is not JsonArray { Count: > 0 } candidates || candidates[0] is not JsonObject candidate)
        {
            return string.Empty;
        }

        if ((string?)candidate["finishReason"] is { Length: > 0 } finishReason)
        {
            FinishReason = finishReason;
        }

        if (candidate["content"]?["parts"] is not JsonArray parts)
        {
            return string.Empty;
        }

        var delta = new StringBuilder();
        foreach (var node in parts)
        {
            if (node is not JsonObject part)
            {
                continue;
            }

            var isThought = part["thought"] is JsonValue thought && thought.TryGetValue<bool>(out var t) && t;
            if (!isThought && part["text"] is JsonValue textValue && textValue.TryGetValue<string>(out var text))
            {
                delta.Append(text);
            }

            if (IsPlainText(part) && _parts.Count > 0 && IsPlainText(_parts[^1]))
            {
                _parts[^1]["text"] = (string?)_parts[^1]["text"] + (string?)part["text"];
            }
            else
            {
                _parts.Add((JsonObject)part.DeepClone());
            }
        }

        _visibleText.Append(delta);
        return delta.ToString();
    }

    public AIResponse Build(string requestedModel)
    {
        var turn = new JsonObject
        {
            ["role"] = "model",
            ["parts"] = new JsonArray([.. _parts.Select(p => (JsonNode)p.DeepClone())]),
        };

        var calls = _parts
            .Select(p => p["functionCall"])
            .OfType<JsonObject>()
            .Select(c => new AIFunctionCall(
                (string?)c["id"],
                (string?)c["name"] ?? string.Empty,
                c["args"]?.ToJsonString() ?? "{}"))
            .ToList();

        return new AIResponse(
            _visibleText.ToString(),
            _parts.Count > 0 ? turn.ToJsonString() : null,
            FinishReason,
            ParseUsage(_usage),
            requestedModel)
        {
            FunctionCalls = calls,
        };
    }

    /// <summary>A part with only a "text" field (no signature, not a thought) can be merged.</summary>
    private static bool IsPlainText(JsonObject part) =>
        part.Count == 1 && part["text"] is JsonValue value && value.TryGetValue<string>(out _);

    private static AIUsage? ParseUsage(JsonObject? usage)
    {
        if (usage is null)
        {
            return null;
        }

        static int Read(JsonObject o, string name) =>
            o[name] is JsonValue v && v.TryGetValue<int>(out var i) ? i : 0;

        var input = Read(usage, "promptTokenCount");
        var output = Read(usage, "candidatesTokenCount");
        var thinking = Read(usage, "thoughtsTokenCount");
        var cached = Read(usage, "cachedContentTokenCount");
        var total = Read(usage, "totalTokenCount");
        return new AIUsage(input, output, thinking, cached, total > 0 ? total : input + output + thinking);
    }
}
