using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using GeminiCodingAgent.Application.Common;
using GeminiCodingAgent.Application.Interfaces.AI;

namespace GeminiCodingAgent.Infrastructure.AI.Fake;

/// <summary>
/// Offline AI used by tests and for running the app without a Gemini key (AI:Provider = "Fake").
/// It echoes the last user message. A message containing "[fake-error]" makes it fail.
/// </summary>
internal sealed class FakeAIChatService : IAIChatService
{
    public const string ErrorTrigger = "[fake-error]";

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
}
