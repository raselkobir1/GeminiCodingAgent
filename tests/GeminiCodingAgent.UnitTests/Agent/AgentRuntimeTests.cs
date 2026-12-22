using System.Text.Json.Nodes;
using GeminiCodingAgent.Application.Features.Agent;
using GeminiCodingAgent.Application.Features.Agent.Runtime;
using GeminiCodingAgent.Application.Features.Agent.Tools;
using GeminiCodingAgent.Application.Interfaces.AI;
using GeminiCodingAgent.Domain.Entities;
using GeminiCodingAgent.Domain.Enums;

namespace GeminiCodingAgent.UnitTests.Agent;

public sealed class AgentRuntimeTests
{
    private static readonly Guid RunId = Guid.NewGuid();

    private static AgentStep Step(int sequence, AgentStepKind kind, string? text = null, string? data = null,
        string? callId = null, string? tool = null, ToolOutcome? outcome = null, string? payload = null) =>
        new(RunId, sequence, kind, DateTime.UtcNow)
        {
            Text = text,
            Data = data,
            ToolCallId = callId,
            ToolName = tool,
            Outcome = outcome,
            ProviderPayload = payload,
        };

    private const string TwoCalls = """{"calls":[{"id":"1-0","name":"read_file","arguments":{"path":"a.cs"}},{"id":"1-1","name":"list_files","arguments":{}}]}""";
    private const string Payload = """{"role":"model","parts":[{"functionCall":{"id":"g-1","name":"read_file","args":{"path":"a.cs"}},"thoughtSignature":"sig"},{"functionCall":{"id":"g-2","name":"list_files","args":{}}}]}""";

    [Fact]
    public void Pending_calls_are_the_latest_turns_calls_without_results()
    {
        List<AgentStep> steps =
        [
            Step(0, AgentStepKind.Task, "task"),
            Step(1, AgentStepKind.ModelTurn, "", TwoCalls, payload: Payload),
            Step(2, AgentStepKind.ToolResult, "content", callId: "1-0", tool: "read_file", outcome: ToolOutcome.Succeeded),
        ];

        var pending = AgentRunProcessor.PendingCalls(steps);

        var call = Assert.Single(pending);
        Assert.Equal(("1-1", "g-2", "list_files"), (call.Id, call.ProviderId, call.Name));
    }

    [Fact]
    public void Messages_are_rebuilt_with_the_raw_model_turn_and_function_responses()
    {
        List<AgentStep> steps =
        [
            Step(0, AgentStepKind.Task, "fix it"),
            Step(1, AgentStepKind.Status, data: """{"status":"running"}"""),
            Step(2, AgentStepKind.ModelTurn, "Looking.", TwoCalls, payload: Payload),
            Step(3, AgentStepKind.ToolResult, "file text", callId: "1-0", tool: "read_file", outcome: ToolOutcome.Succeeded),
            Step(4, AgentStepKind.ToolResult, "Access blocked", callId: "1-1", tool: "list_files", outcome: ToolOutcome.Blocked),
        ];

        var messages = AgentRunProcessor.BuildMessages(steps);

        Assert.Equal([AIRole.User, AIRole.Model, AIRole.User, AIRole.User], messages.Select(m => m.Role));
        Assert.Equal(Payload, messages[1].ProviderPayload);
        Assert.Equal(new AIFunctionResponse("g-1", "read_file", "file text", false), Assert.Single(messages[2].FunctionResponses));
        Assert.Equal(new AIFunctionResponse("g-2", "list_files", "Access blocked", true), Assert.Single(messages[3].FunctionResponses));
    }

    [Fact]
    public void Long_tool_output_keeps_head_and_tail()
    {
        var text = new string('a', 600) + new string('b', 400);
        var shortened = AgentRunProcessor.Truncate(text, 100);
        Assert.StartsWith(new string('a', 60), shortened, StringComparison.Ordinal);
        Assert.EndsWith(new string('b', 40), shortened, StringComparison.Ordinal);
        Assert.Contains("[truncated 900 characters]", shortened, StringComparison.Ordinal);
        Assert.Equal("short", AgentRunProcessor.Truncate("short", 100));
    }

    [Fact]
    public void Arguments_are_checked_against_the_definition()
    {
        var tool = new ToolDefinition("t", "d", ToolRiskLevel.Read,
            [new("path", "string", "p"), new("depth", "integer", "d", Required: false), new("all", "boolean", "a", Required: false)]);

        Assert.Null(ToolArguments.Validate(tool, JsonNode.Parse("""{"path":"a","depth":2,"all":true}""")!.AsObject()));
        Assert.Contains("Missing required argument 'path'", ToolArguments.Validate(tool, []), StringComparison.Ordinal);
        Assert.Contains("must be a string", ToolArguments.Validate(tool, JsonNode.Parse("""{"path":1}""")!.AsObject()), StringComparison.Ordinal);
        Assert.Contains("must be a integer", ToolArguments.Validate(tool, JsonNode.Parse("""{"path":"a","depth":1.5}""")!.AsObject()), StringComparison.Ordinal);
        Assert.Contains("Unknown argument 'x'", ToolArguments.Validate(tool, JsonNode.Parse("""{"path":"a","x":1}""")!.AsObject()), StringComparison.Ordinal);
    }

    [Fact]
    public void Tool_schema_lists_typed_properties_and_required_ones()
    {
        var tool = new ToolDefinition("t", "d", ToolRiskLevel.Read, [new("path", "string", "p"), new("n", "integer", "n", Required: false)]);
        var schema = JsonNode.Parse(tool.ParametersSchema())!;
        Assert.Equal("object", (string?)schema["type"]);
        Assert.Equal("integer", (string?)schema["properties"]!["n"]!["type"]);
        Assert.Equal(["path"], schema["required"]!.AsArray().Select(n => (string?)n));
    }

    [Theory]
    [InlineData(AgentRunStatus.AwaitingApproval, "awaiting-approval")]
    [InlineData(AgentRunStatus.TimedOut, "timed-out")]
    [InlineData(AgentRunStatus.Queued, "queued")]
    public void Status_names_are_kebab_case(AgentRunStatus status, string name)
    {
        Assert.Equal(name, AgentNames.Of(status));
        Assert.True(AgentNames.TryParse<AgentRunStatus>(name, out var parsed));
        Assert.Equal(status, parsed);
    }

    [Fact]
    public void Default_policies_follow_risk()
    {
        Assert.Equal(ToolPolicy.Allow, ToolPolicyManager.DefaultFor(ToolRiskLevel.Read));
        Assert.Equal(ToolPolicy.RequireApproval, ToolPolicyManager.DefaultFor(ToolRiskLevel.Write));
        Assert.Equal(ToolPolicy.RequireApproval, ToolPolicyManager.DefaultFor(ToolRiskLevel.Overwrite));
        Assert.Equal(ToolPolicy.RequireApproval, ToolPolicyManager.DefaultFor(ToolRiskLevel.Execute));
    }

    [Fact]
    public void Approvals_are_decided_only_once()
    {
        var approval = new ToolApproval(RunId, Guid.NewGuid(), "1-0", "edit_file", "{}", "Edit a.cs", null, DateTime.UtcNow, DateTime.UtcNow.AddMinutes(30));
        approval.Approve(DateTime.UtcNow);
        Assert.Throws<InvalidOperationException>(() => approval.Reject("no", DateTime.UtcNow));

        approval.MarkExecutionStarted(DateTime.UtcNow);
        Assert.Throws<InvalidOperationException>(() => approval.MarkExecutionStarted(DateTime.UtcNow));
    }
}
