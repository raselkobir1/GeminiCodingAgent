using System.Text.Json.Nodes;
using GeminiCodingAgent.Application.Common;
using GeminiCodingAgent.Infrastructure.AI.Gemini;

namespace GeminiCodingAgent.UnitTests.AI;

public sealed class GeminiTurnAccumulatorTests
{
    private static JsonNode Chunk(string json) => JsonNode.Parse(json)!;

    [Fact]
    public void Merges_plain_text_parts_and_returns_deltas()
    {
        var acc = new GeminiTurnAccumulator();

        Assert.Equal("Hello", acc.Add(Chunk("""{"candidates":[{"content":{"role":"model","parts":[{"text":"Hello"}]}}]}""")));
        Assert.Equal(" world", acc.Add(Chunk("""{"candidates":[{"content":{"role":"model","parts":[{"text":" world"}]},"finishReason":"STOP"}],"usageMetadata":{"promptTokenCount":4,"candidatesTokenCount":2,"totalTokenCount":6}}""")));

        var response = acc.Build("gemini-helium");
        Assert.Equal("Hello world", response.Text);
        Assert.Equal("STOP", response.FinishReason);
        Assert.Equal(new(4, 2, 0, 0, 6), response.Usage);

        var turn = JsonNode.Parse(response.ProviderPayload!)!;
        Assert.Equal("model", (string?)turn["role"]);
        Assert.Single(turn["parts"]!.AsArray());
        Assert.Equal("Hello world", (string?)turn["parts"]![0]!["text"]);
    }

    [Fact]
    public void Keeps_signed_parts_separate_and_unchanged()
    {
        var acc = new GeminiTurnAccumulator();
        acc.Add(Chunk("""{"candidates":[{"content":{"parts":[{"text":"A"}]}}]}"""));
        acc.Add(Chunk("""{"candidates":[{"content":{"parts":[{"text":"B","thoughtSignature":"sig-1"}]}}]}"""));
        acc.Add(Chunk("""{"candidates":[{"content":{"parts":[{"text":"C"}]},"finishReason":"STOP"}]}"""));

        var response = acc.Build("m");
        var parts = JsonNode.Parse(response.ProviderPayload!)!["parts"]!.AsArray();

        Assert.Equal(3, parts.Count);
        Assert.Equal("sig-1", (string?)parts[1]!["thoughtSignature"]);
        Assert.Equal("ABC", response.Text);
    }

    [Fact]
    public void Excludes_thought_text_from_visible_text_but_keeps_it_in_the_turn()
    {
        var acc = new GeminiTurnAccumulator();
        var delta = acc.Add(Chunk("""{"candidates":[{"content":{"parts":[{"text":"thinking...","thought":true},{"text":"Answer"}]},"finishReason":"STOP"}],"usageMetadata":{"promptTokenCount":1,"candidatesTokenCount":1,"thoughtsTokenCount":7}}"""));

        Assert.Equal("Answer", delta);
        var response = acc.Build("m");
        Assert.Equal("Answer", response.Text);
        Assert.Equal(2, JsonNode.Parse(response.ProviderPayload!)!["parts"]!.AsArray().Count);
        Assert.Equal(7, response.Usage!.ThinkingTokens);
        Assert.Equal(9, response.Usage.TotalTokens);
    }

    [Fact]
    public void Error_chunk_throws_provider_exception()
    {
        var acc = new GeminiTurnAccumulator();
        var ex = Assert.Throws<AIProviderException>(() =>
            acc.Add(Chunk("""{"error":{"code":503,"message":"overloaded"}}""")));
        Assert.Equal(503, ex.StatusCode);
        Assert.Contains("overloaded", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Blocked_prompt_throws_provider_exception()
    {
        var acc = new GeminiTurnAccumulator();
        Assert.Throws<AIProviderException>(() =>
            acc.Add(Chunk("""{"promptFeedback":{"blockReason":"SAFETY"}}""")));
    }

    [Fact]
    public void Collects_function_calls_and_keeps_them_in_the_turn()
    {
        var accumulator = new GeminiTurnAccumulator();
        accumulator.Add(Chunk("""{"candidates":[{"content":{"role":"model","parts":[{"text":"Let me look."}]}}]}"""));
        accumulator.Add(Chunk("""{"candidates":[{"content":{"role":"model","parts":[{"functionCall":{"id":"x1","name":"read_file","args":{"path":"a.cs"}},"thoughtSignature":"s1"}]},"finishReason":"STOP"}]}"""));

        var response = accumulator.Build("m");

        var call = Assert.Single(response.FunctionCalls);
        Assert.Equal(("x1", "read_file", """{"path":"a.cs"}"""), (call.Id, call.Name, call.ArgumentsJson));
        Assert.Equal("Let me look.", response.Text);
        Assert.Contains("\"thoughtSignature\":\"s1\"", response.ProviderPayload, StringComparison.Ordinal);
    }
}
