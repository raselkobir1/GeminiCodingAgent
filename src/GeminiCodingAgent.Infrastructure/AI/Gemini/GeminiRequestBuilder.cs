using System.Text.Json.Nodes;
using GeminiCodingAgent.Application.Interfaces.AI;

namespace GeminiCodingAgent.Infrastructure.AI.Gemini;

/// <summary>Builds a generateContent request body from a provider-neutral request.</summary>
internal static class GeminiRequestBuilder
{
    public static JsonObject Build(AIRequest request)
    {
        var contents = new JsonArray();
        JsonObject? previous = null;

        foreach (var message in request.Messages)
        {
            if (message.Role == AIRole.Model && TryParseStoredTurn(message.ProviderPayload) is { } storedTurn)
            {
                // Send the model's own turn back exactly as received (keeps thought signatures valid).
                contents.Add(storedTurn);
                previous = storedTurn;
                continue;
            }

            var role = message.Role == AIRole.User ? "user" : "model";
            var part = new JsonObject { ["text"] = message.Text };

            // Merge consecutive user turns (e.g. after a failed answer) into one turn.
            if (role == "user" && previous is not null && (string?)previous["role"] == "user"
                && previous["parts"] is JsonArray previousParts)
            {
                previousParts.Add(part);
                continue;
            }

            var content = new JsonObject { ["role"] = role, ["parts"] = new JsonArray(part) };
            contents.Add(content);
            previous = content;
        }

        var body = new JsonObject { ["contents"] = contents };

        if (!string.IsNullOrWhiteSpace(request.SystemInstruction))
        {
            body["systemInstruction"] = new JsonObject
            {
                ["parts"] = new JsonArray(new JsonObject { ["text"] = request.SystemInstruction }),
            };
        }

        if (request.MaxOutputTokens is { } maxTokens)
        {
            body["generationConfig"] = new JsonObject { ["maxOutputTokens"] = maxTokens };
        }

        return body;
    }

    private static JsonObject? TryParseStoredTurn(string? payload)
    {
        if (string.IsNullOrWhiteSpace(payload))
        {
            return null;
        }

        try
        {
            if (JsonNode.Parse(payload) is JsonObject turn && turn["parts"] is JsonArray { Count: > 0 })
            {
                turn["role"] = "model";
                return turn;
            }
        }
        catch (System.Text.Json.JsonException)
        {
            // Fall back to plain text below.
        }

        return null;
    }
}
