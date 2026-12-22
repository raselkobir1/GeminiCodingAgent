using System.Text.Json.Nodes;
using GeminiCodingAgent.Application.Common;
using GeminiCodingAgent.Application.Features.Agent.Tools;
using GeminiCodingAgent.Application.Features.Agent.Tools.Mcp;
using GeminiCodingAgent.Application.Features.Workspaces;
using GeminiCodingAgent.Application.Interfaces.FileSystem;
using GeminiCodingAgent.Application.Interfaces.Persistence;
using GeminiCodingAgent.Application.Options;
using GeminiCodingAgent.Application.Security;
using GeminiCodingAgent.Domain.Enums;
using NSubstitute;

namespace GeminiCodingAgent.UnitTests.Agent;

public sealed class McpRoutingTests
{
    private sealed class FakeProvider(params ToolDefinition[] tools) : IToolProvider
    {
        public IReadOnlyList<ToolDefinition> GetTools() => tools;

        public Task<ToolPreview> PreviewAsync(ToolInvocation invocation, ToolExecutionContext context, CancellationToken ct) =>
            Task.FromResult(new ToolPreview("local preview", null));

        public Task<ToolResult> ExecuteAsync(ToolInvocation invocation, ToolExecutionContext context, CancellationToken ct) =>
            Task.FromResult(new ToolResult("local"));
    }

    private static readonly ToolDefinition Read = new("read_file", "r", ToolRiskLevel.Read, [new("path", "string", "p")]);
    private static readonly ToolDefinition Edit = new("edit_file", "e", ToolRiskLevel.Write, []);
    private static readonly ToolDefinition Build = new("dotnet_build", "b", ToolRiskLevel.Execute, []);

    private static WorkspaceManager Workspaces()
    {
        var options = Microsoft.Extensions.Options.Options.Create(new WorkspaceOptions());
        return new WorkspaceManager(Substitute.For<IWorkspaceRepository>(), Substitute.For<IUnitOfWork>(),
            Substitute.For<IFileSystem>(), new SecretFileFilter(options), TimeProvider.System);
    }

    private static IMcpToolHost Host(params McpToolInfo[] catalog)
    {
        var host = Substitute.For<IMcpToolHost>();
        host.GetCatalog().Returns(catalog);
        return host;
    }

    private static McpToolInfo Info(string name, string schema = """{"type":"object","properties":{}}""") => new(name, name, schema);

    [Fact]
    public void Read_and_command_tools_go_to_the_server_but_writes_stay_local()
    {
        var registry = new ToolRegistry(
            [new FakeProvider(Read, Edit, Build)], Host(Info("read_file"), Info("edit_file"), Info("dotnet_build")), Workspaces());

        Assert.True(registry.TryGet("read_file", out var read, out var readDefinition));
        Assert.IsType<McpToolProvider>(read);
        Assert.Same(Read, readDefinition);
        Assert.True(registry.TryGet("dotnet_build", out var build, out _));
        Assert.IsType<McpToolProvider>(build);
        Assert.True(registry.TryGet("edit_file", out var edit, out _));
        Assert.IsType<FakeProvider>(edit);
    }

    [Fact]
    public void Without_a_catalog_everything_runs_in_process()
    {
        var host = Substitute.For<IMcpToolHost>();
        host.GetCatalog().Returns((IReadOnlyList<McpToolInfo>?)null);
        var registry = new ToolRegistry([new FakeProvider(Read)], host, Workspaces());

        Assert.True(registry.TryGet("read_file", out var provider, out _));
        Assert.IsType<FakeProvider>(provider);
    }

    [Fact]
    public async Task Previews_still_come_from_the_built_in_tool()
    {
        var registry = new ToolRegistry([new FakeProvider(Build)], Host(Info("dotnet_build")), Workspaces());
        registry.TryGet("dotnet_build", out var provider, out _);

        var preview = await provider.PreviewAsync(new ToolInvocation("1", "dotnet_build", []), new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()),
            TestContext.Current.CancellationToken);

        Assert.Equal("local preview", preview.Summary);
    }

    [Fact]
    public void Unknown_server_tools_need_approval_and_simple_arguments()
    {
        var registry = new ToolRegistry([], Host(
            Info("lint", """{"type":"object","properties":{"path":{"type":"string","description":"p"},"fix":{"type":"boolean"}},"required":["path"]}"""),
            Info("complex", """{"type":"object","properties":{"opts":{"type":"object"}}}""")), Workspaces());

        Assert.True(registry.TryGet("lint", out _, out var lint));
        Assert.Equal(ToolRiskLevel.Execute, lint.Risk);
        Assert.Equal([("path", true), ("fix", false)], lint.Parameters.Select(p => (p.Name, p.Required)));
        Assert.False(registry.TryGet("complex", out _, out _));
    }

    [Fact]
    public void Wire_format_round_trips_results_and_errors()
    {
        var success = McpWire.ToResult("out", false, McpWire.Success(new ToolResult("out", new JsonObject { ["exitCode"] = 1 })
        {
            IsFailure = true,
            LogMessage = "exit code 1",
        }));
        Assert.Equal(("out", true, "exit code 1", 1), (success.Output, success.IsFailure, success.LogMessage, (int?)success.Data!["exitCode"]));

        var blocked = Assert.Throws<PathAccessDeniedException>(() => McpWire.ToResult(
            McpWire.BlockedPrefix + "secret", true, McpWire.Blocked(new PathAccessDeniedException(PathDenialReason.SecretFile, "secret"))));
        Assert.Equal((PathDenialReason.SecretFile, "secret"), (blocked.Reason, blocked.Message));

        var failed = Assert.Throws<ToolException>(() => McpWire.ToResult("old_text was not found", true, McpWire.ToolError()));
        Assert.Equal("old_text was not found", failed.Message);
    }
}
