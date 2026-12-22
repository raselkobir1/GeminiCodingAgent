using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GeminiCodingAgent.Application.Features.Agent;
using GeminiCodingAgent.IntegrationTests.Infrastructure;
using ModelContextProtocol.Client;

namespace GeminiCodingAgent.IntegrationTests;

/// <summary>Phase 5: read and command tools run in the MCP server; writes, approvals and undo stay in the API.</summary>
[Collection(PostgresCollection.Name)]
public sealed class McpTests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private readonly AgentTestProject _project = new();
    private ApiFactory _factory = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _project.Write("src/Greeter.cs", "public class Greeter { }\n");
        _project.Write(".env", "API_KEY=do-not-leak");
        _factory = new ApiFactory(postgres);
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        await _factory.DisposeAsync();
        _project.Dispose();
    }

    private static string Call(string tool, object args) => $"call: {tool} {AgentApi.Json(args)}";

    private async Task<List<AgentStepDto>> RunAsync(string task)
    {
        var client = await _factory.CreateAuthenticatedClientAsync(Ct);
        var workspaceId = await AgentApi.RegisterAsync(client, _project.Root, Ct);
        var allow = await client.PutAsJsonAsync("/api/tool-policies", new SetToolPolicyRequest("create_file", workspaceId, "allow"), Ct);
        Assert.Equal(HttpStatusCode.OK, allow.StatusCode);

        var run = await AgentApi.StartAsync(client, workspaceId, task, Ct);
        run = await AgentApi.WaitAsync(client, run.Id, TimeSpan.FromMinutes(1), Ct, "completed", "failed");
        Assert.Equal("completed", run.Status);
        return [.. (await AgentApi.StepsAsync(client, run.Id, Ct)).Where(s => s.Kind == "tool-result")];
    }

    private static string? Via(AgentStepDto step) =>
        step.Data is { } data && data.TryGetProperty("via", out var via) ? via.GetString() : null;

    [Fact]
    public async Task Reads_run_in_the_mcp_server_and_writes_stay_in_the_api()
    {
        var results = await RunAsync(string.Join('\n',
            "Look around.",
            Call("read_file", new { path = "src/Greeter.cs" }),
            Call("read_file", new { path = ".env" }),
            Call("create_file", new { path = "notes.md", content = "hi" })));

        Assert.Equal(("succeeded", "mcp"), (results[0].Outcome, Via(results[0])));
        Assert.Contains("public class Greeter", results[0].Text, StringComparison.Ordinal);

        // Blocked in the server, and still recorded as blocked (not just failed) by the API.
        Assert.Equal("blocked", results[1].Outcome);
        Assert.DoesNotContain("do-not-leak", results[1].Text, StringComparison.Ordinal);

        Assert.Equal("succeeded", results[2].Outcome);
        Assert.Null(Via(results[2]));
        Assert.True(results[2].Data!.Value.TryGetProperty("changeSetId", out _));
    }

    [Fact]
    public async Task Tools_run_inside_the_api_when_the_server_cannot_start()
    {
        _factory.Settings["Mcp:ServerPath"] = Path.Combine(_project.Root, "missing", "server.dll");

        var results = await RunAsync(Call("read_file", new { path = "src/Greeter.cs" }));

        Assert.Equal("succeeded", results[0].Outcome);
        Assert.Null(Via(results[0]));
    }

    [Fact]
    public async Task The_server_enforces_the_rules_itself()
    {
        await using var client = await McpClient.CreateAsync(
            new StdioClientTransport(new StdioClientTransportOptions
            {
                Command = "dotnet",
                Arguments = [McpServerPath.Value, "--root", _project.Root],
                Name = "test",
            }),
            cancellationToken: Ct);

        // Read-only by default: no commands and no writes unless the starter allows them.
        var tools = (await client.ListToolsAsync(cancellationToken: Ct)).Select(t => t.Name).ToList();
        Assert.Contains("read_file", tools);
        Assert.DoesNotContain("dotnet_build", tools);
        Assert.DoesNotContain("edit_file", tools);

        var denied = await client.CallToolAsync("dotnet_build", new Dictionary<string, object?>(), cancellationToken: Ct);
        Assert.True(denied.IsError);

        foreach (var path in new[] { ".env", "../outside.cs", "src/../../outside.cs" })
        {
            var result = await client.CallToolAsync("read_file", new Dictionary<string, object?> { ["path"] = path }, cancellationToken: Ct);
            Assert.True(result.IsError, path);
            Assert.Equal("blocked", result.StructuredContent!.Value.GetProperty("errorKind").GetString());
        }

        var unknownArgument = await client.CallToolAsync(
            "read_file", new Dictionary<string, object?> { ["path"] = "src/Greeter.cs", ["extra"] = 1 }, cancellationToken: Ct);
        Assert.True(unknownArgument.IsError);
    }

    [Fact]
    public async Task The_server_refuses_a_home_folder_as_root()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        await Assert.ThrowsAnyAsync<Exception>(async () =>
        {
            await using var client = await McpClient.CreateAsync(
                new StdioClientTransport(new StdioClientTransportOptions
                {
                    Command = "dotnet",
                    Arguments = [McpServerPath.Value, "--root", home],
                    Name = "test",
                }),
                cancellationToken: Ct);
        });
    }

    [Fact]
    public async Task Server_tool_schema_matches_the_built_in_definition()
    {
        await using var client = await McpClient.CreateAsync(
            new StdioClientTransport(new StdioClientTransportOptions
            {
                Command = "dotnet",
                Arguments = [McpServerPath.Value, "--root", _project.Root, "--allow-commands"],
                Name = "test",
            }),
            cancellationToken: Ct);

        var build = (await client.ListToolsAsync(cancellationToken: Ct)).Single(t => t.Name == "dotnet_build");
        var properties = build.JsonSchema.GetProperty("properties").EnumerateObject().Select(p => p.Name).ToList();
        Assert.Equal(["project", "configuration", "no_restore"], properties);
        Assert.True(build.ProtocolTool.Annotations!.DestructiveHint);
        Assert.Equal(JsonValueKind.Object, build.JsonSchema.ValueKind);
    }
}
