using GeminiCodingAgent.Application.Interfaces.AI;
using GeminiCodingAgent.Infrastructure.AI.Gemini;

namespace GeminiCodingAgent.UnitTests.AI;

public sealed class GeminiRequestBuilderTests
{
    [Fact]
    public void Builds_contents_system_instruction_and_generation_config()
    {
        var body = GeminiRequestBuilder.Build(new AIRequest(
            "gemini-helium",
            "Be brief.",
            [new AIMessage(AIRole.User, "Hi"), new AIMessage(AIRole.Model, "Hello"), new AIMessage(AIRole.User, "Bye")],
            1024));

        var contents = body["contents"]!.AsArray();
        Assert.Equal(3, contents.Count);
        Assert.Equal("user", (string?)contents[0]!["role"]);
        Assert.Equal("model", (string?)contents[1]!["role"]);
        Assert.Equal("Bye", (string?)contents[2]!["parts"]![0]!["text"]);
        Assert.Equal("Be brief.", (string?)body["systemInstruction"]!["parts"]![0]!["text"]);
        Assert.Equal(1024, (int?)body["generationConfig"]!["maxOutputTokens"]);
    }

    [Fact]
    public void Sends_stored_model_turn_back_unchanged_including_signature()
    {
        const string stored = """{"role":"model","parts":[{"text":"","thoughtSignature":"abc=="},{"text":"Hello"}]}""";
        var body = GeminiRequestBuilder.Build(new AIRequest(
            "m", null, [new AIMessage(AIRole.User, "Hi"), new AIMessage(AIRole.Model, "Hello", stored), new AIMessage(AIRole.User, "Next")]));

        var modelTurn = body["contents"]!.AsArray()[1]!;
        Assert.Equal("abc==", (string?)modelTurn["parts"]![0]!["thoughtSignature"]);
        Assert.Equal(2, modelTurn["parts"]!.AsArray().Count);
        Assert.Null(body["systemInstruction"]);
    }

    [Fact]
    public void Merges_consecutive_user_turns()
    {
        var body = GeminiRequestBuilder.Build(new AIRequest(
            "m", null, [new AIMessage(AIRole.User, "First"), new AIMessage(AIRole.User, "Second")]));

        var contents = body["contents"]!.AsArray();
        Assert.Single(contents);
        Assert.Equal(2, contents[0]!["parts"]!.AsArray().Count);
    }

    [Fact]
    public void Invalid_stored_payload_falls_back_to_text()
    {
        var body = GeminiRequestBuilder.Build(new AIRequest(
            "m", null, [new AIMessage(AIRole.User, "Hi"), new AIMessage(AIRole.Model, "Plain", "not json")]));

        Assert.Equal("Plain", (string?)body["contents"]!.AsArray()[1]!["parts"]![0]!["text"]);
    }
}
