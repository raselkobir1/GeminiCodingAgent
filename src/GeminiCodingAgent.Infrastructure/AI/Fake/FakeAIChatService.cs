using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using GeminiCodingAgent.Application.Common;
using GeminiCodingAgent.Application.Interfaces.AI;

namespace GeminiCodingAgent.Infrastructure.AI.Fake;

/// <summary>
/// Offline AI used by tests and for running the app without a Gemini key (AI:Provider = "Fake").
/// Chat: it echoes the last user message. A message containing "[fake-error]" makes it fail.
/// Agent (tools offered): each line "call: tool_name {json}" in the task becomes one function call, in order;
/// "$sha" in the JSON is replaced by the latest sha256 seen in a tool result. "[fake-slow]" slows streaming down.
/// </summary>
internal sealed partial class FakeAIChatService : IAIChatService
{
    public const string ErrorTrigger = "[fake-error]";
    public const string SlowTrigger = "[fake-slow]";

    public async Task<AIResponse> GetResponseAsync(AIRequest request, CancellationToken cancellationToken)
    {
        await foreach (var chunk in StreamResponseAsync(request, cancellationToken))
        {
            if (chunk is AIStreamCompleted completed)
            {
                return completed.Response;
            }
        }

        throw new AIProviderException("The fake response ended unexpectedly.");
    }

    public async IAsyncEnumerable<AIStreamChunk> StreamResponseAsync(
        AIRequest request, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (request.Tools.Count > 0)
        {
            await foreach (var chunk in AgentScriptAsync(request, cancellationToken))
            {
                yield return chunk;
            }

            yield break;
        }

        var lastUserMessage = request.Messages.LastOrDefault(m => m.Role == AIRole.User);
        var lastUser = lastUserMessage?.Text ?? string.Empty;
        var files = lastUserMessage?.Attachments ?? [];
        if (lastUser.Contains(ErrorTrigger, StringComparison.Ordinal))
        {
            throw new AIProviderException("Fake provider error (requested by the test message).", 500);
        }

        var fileInfo = files.Count == 0 ? string.Empty : $", files: {string.Join(", ", files.Select(f => f.FileName))}";
        var answer = $"Fake answer ({request.Messages.Count} message(s) in context{fileInfo}): {lastUser}";
        var words = answer.Split(' ');
        for (var i = 0; i < words.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await Task.Yield();
            yield return new AITextDelta(i == 0 ? words[i] : " " + words[i]);
        }

        var payload = new JsonObject
        {
            ["role"] = "model",
            ["parts"] = new JsonArray(new JsonObject { ["text"] = answer }),
        }.ToJsonString();

        var input = request.Messages.Sum(m => m.Text.Length) / 4;
        var output = answer.Length / 4;
        yield return new AIStreamCompleted(
            new AIResponse(answer, payload, "STOP", new AIUsage(input, output, 0, 0, input + output), request.Model));
    }

    private static async IAsyncEnumerable<AIStreamChunk> AgentScriptAsync(
        AIRequest request, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var task = request.Messages.FirstOrDefault(m => m.Role == AIRole.User)?.Text ?? string.Empty;
        if (task.Contains(ErrorTrigger, StringComparison.Ordinal))
        {
            throw new AIProviderException("Fake provider error (requested by the test message).", 500);
        }

        var delay = task.Contains(SlowTrigger, StringComparison.Ordinal) ? TimeSpan.FromMilliseconds(150) : TimeSpan.Zero;
        var script = task.Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.StartsWith("call:", StringComparison.Ordinal))
            .Select(l => l[5..].Trim())
            .ToList();
        var turn = request.Messages.Count(m => m.Role == AIRole.Model);
        var usage = new AIUsage(100, 20, 0, 0, 120);

        if (turn < script.Count)
        {
            var line = script[turn];
            var space = line.IndexOf(' ', StringComparison.Ordinal);
            var name = space < 0 ? line : line[..space];
            var json = space < 0 ? "{}" : line[(space + 1)..].Replace("$sha", LatestSha(request), StringComparison.Ordinal);
            var text = $"Step {turn + 1}: calling {name}.";
            await Task.Delay(delay, cancellationToken);
            yield return new AITextDelta(text);

            var id = $"fake-call-{turn}";
            JsonNode? args;
            try
            {
                args = JsonNode.Parse(json);
            }
            catch (System.Text.Json.JsonException)
            {
                args = JsonValue.Create(json);
            }

            var payload = new JsonObject
            {
                ["role"] = "model",
                ["parts"] = new JsonArray(
                    new JsonObject { ["text"] = text },
                    new JsonObject { ["functionCall"] = new JsonObject { ["id"] = id, ["name"] = name, ["args"] = args } }),
            }.ToJsonString();
            yield return new AIStreamCompleted(new AIResponse(text, payload, "STOP", usage, request.Model)
            {
                FunctionCalls = [new AIFunctionCall(id, name, json)],
            });
            yield break;
        }

        var last = request.Messages.LastOrDefault(m => m.FunctionResponses.Count > 0)?.FunctionResponses[^1];
        var answer = last is null
            ? $"Fake agent answer: {task}"
            : $"Fake agent finished. Last tool result ({last.Name}{(last.IsError ? ", error" : string.Empty)}): {Shorten(last.Output, 300)}";
        foreach (var word in answer.Split(' '))
        {
            await Task.Delay(delay, cancellationToken);
            yield return new AITextDelta(word + " ");
        }

        var finalPayload = new JsonObject
        {
            ["role"] = "model",
            ["parts"] = new JsonArray(new JsonObject { ["text"] = answer }),
        }.ToJsonString();
        yield return new AIStreamCompleted(new AIResponse(answer, finalPayload, "STOP", usage, request.Model));
    }

    private static string LatestSha(AIRequest request)
    {
        foreach (var message in request.Messages.AsEnumerable().Reverse())
        {
            foreach (var response in message.FunctionResponses.Reverse())
            {
                var match = ShaPattern().Match(response.Output);
                if (match.Success)
                {
                    return match.Groups[1].Value;
                }
            }
        }

        return "no-sha-yet";
    }

    private static string Shorten(string text, int max) => text.Length <= max ? text : text[..max] + "...";

    [System.Text.RegularExpressions.GeneratedRegex("sha256: ([0-9a-f]{64})")]
    private static partial System.Text.RegularExpressions.Regex ShaPattern();
}
