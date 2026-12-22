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

    [Fact]
    public void Sends_attachments_before_the_message_text()
    {
        var message = new AIMessage(AIRole.User, "What is in these?")
        {
            Attachments =
            [
                new AIAttachment("notes.md", "text/plain", "# Notes", null),
                new AIAttachment("screen.png", "image/png", null, [1, 2, 3]),
            ],
        };

        var parts = GeminiRequestBuilder.Build(new AIRequest("m", null, [message]))["contents"]!.AsArray()[0]!["parts"]!.AsArray();

        Assert.Equal(3, parts.Count);
        Assert.Contains("<attached_file name=\"notes.md\">", (string?)parts[0]!["text"], StringComparison.Ordinal);
        Assert.Equal("image/png", (string?)parts[1]!["inlineData"]!["mimeType"]);
        Assert.Equal("AQID", (string?)parts[1]!["inlineData"]!["data"]);
        Assert.Equal("What is in these?", (string?)parts[2]!["text"]);
    }

    [Fact]
    public void Declares_tools_and_sends_function_responses()
    {
        var request = new AIRequest("m", null,
        [
            new AIMessage(AIRole.User, "task"),
            new AIMessage(AIRole.Model, "", """{"role":"model","parts":[{"functionCall":{"id":"c1","name":"read_file","args":{"path":"a"}},"thoughtSignature":"sig"}]}"""),
            new AIMessage(AIRole.User, string.Empty) { FunctionResponses = [new AIFunctionResponse("c1", "read_file", "text", false)] },
            new AIMessage(AIRole.User, string.Empty) { FunctionResponses = [new AIFunctionResponse(null, "list_files", "denied", true)] },
        ])
        {
            Tools = [new AIToolDeclaration("read_file", "Reads", """{"type":"object","properties":{"path":{"type":"string"}}}""")],
        };

        var body = GeminiRequestBuilder.Build(request);

        var declaration = body["tools"]![0]!["functionDeclarations"]![0]!;
        Assert.Equal("read_file", (string?)declaration["name"]);
        Assert.Equal("string", (string?)declaration["parameters"]!["properties"]!["path"]!["type"]);

        var contents = body["contents"]!.AsArray();
        Assert.Equal(3, contents.Count);
        Assert.Equal("sig", (string?)contents[1]!["parts"]![0]!["thoughtSignature"]);

        // Both results go back in one user turn, without an empty text part.
        var parts = contents[2]!["parts"]!.AsArray();
        Assert.Equal(2, parts.Count);
        Assert.Equal("c1", (string?)parts[0]!["functionResponse"]!["id"]);
        Assert.Equal("text", (string?)parts[0]!["functionResponse"]!["response"]!["output"]);
        Assert.Null(parts[1]!["functionResponse"]!["id"]);
        Assert.Equal("denied", (string?)parts[1]!["functionResponse"]!["response"]!["error"]);
    }
}
