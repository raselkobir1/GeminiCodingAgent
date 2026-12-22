using System.Net;
using System.Net.Http.Json;
using GeminiCodingAgent.Application.Features.Agent;
using GeminiCodingAgent.IntegrationTests.Infrastructure;

namespace GeminiCodingAgent.IntegrationTests;

/// <summary>
/// Phase 4: the agent builds the project, reads the compiler error, fixes it and builds again, using the
/// real dotnet SDK on a tiny console project.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class CommandTests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private const string Project = """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <OutputType>Exe</OutputType>
            <TargetFramework>net10.0</TargetFramework>
            <Nullable>enable</Nullable>
          </PropertyGroup>
        </Project>
        """;

    private const string Broken = "System.Console.WriteLine(\"Hello\")\n";

    private readonly ApiFactory _factory = new(postgres);
    private readonly AgentTestProject _project = new();
    private HttpClient _client = null!;
    private Guid _workspaceId;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _project.Write("Hello/Hello.csproj", Project);
        _project.Write("Hello/Program.cs", Broken);
        _client = await _factory.CreateAuthenticatedClientAsync(Ct);
        _workspaceId = await AgentApi.RegisterAsync(_client, _project.Root, Ct);
    }

    public async ValueTask DisposeAsync()
    {
        await _factory.DisposeAsync();
        _project.Dispose();
    }

    private static string Call(string tool, object args) => $"call: {tool} {AgentApi.Json(args)}";

    private async Task AllowAsync(string tool)
    {
        var response = await _client.PutAsJsonAsync("/api/tool-policies", new SetToolPolicyRequest(tool, _workspaceId, "allow"), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Agent_builds_fixes_the_error_and_builds_again()
    {
        await AllowAsync("dotnet_build");
        await AllowAsync("edit_file");
        var build = Call("dotnet_build", new { project = "Hello/Hello.csproj" });
        var task = string.Join('\n',
            "Fix the build.",
            build,
            Call("read_file", new { path = "Hello/Program.cs" }),
            Call("edit_file", new { path = "Hello/Program.cs", old_text = "(\"Hello\")", new_text = "(\"Hello\");", expected_sha256 = "$sha" }),
            build);

        var run = await AgentApi.StartAsync(_client, _workspaceId, task, Ct);
        run = await AgentApi.WaitAsync(_client, run.Id, TimeSpan.FromMinutes(4), Ct, "completed", "failed", "timed-out");
        Assert.Equal("completed", run.Status);

        var builds = (await AgentApi.StepsAsync(_client, run.Id, Ct)).Where(s => s.ToolName == "dotnet_build").ToList();
        Assert.Equal(2, builds.Count);

        Assert.Equal("failed", builds[0].Outcome);
        Assert.Contains("error CS1002", builds[0].Text, StringComparison.Ordinal);
        Assert.Contains("Hello/Program.cs(1,", builds[0].Text!.Replace('\\', '/'), StringComparison.Ordinal);
        Assert.DoesNotContain(_project.Root, builds[0].Text, StringComparison.OrdinalIgnoreCase);
        Assert.True(builds[0].Data!.Value.GetProperty("errors").GetInt32() >= 1);

        Assert.Equal("succeeded", builds[1].Outcome);
        Assert.Equal(0, builds[1].Data!.Value.GetProperty("exitCode").GetInt32());
        Assert.Equal(0, builds[1].Data!.Value.GetProperty("errors").GetInt32());
    }

    [Fact]
    public async Task Command_approval_shows_the_trust_warning_and_the_runs_changes()
    {
        await AllowAsync("edit_file");
        var task = string.Join('\n',
            "Fix and test.",
            Call("read_file", new { path = "Hello/Program.cs" }),
            Call("edit_file", new { path = "Hello/Program.cs", old_text = "(\"Hello\")", new_text = "(\"Hello\");", expected_sha256 = "$sha" }),
            Call("dotnet_test", new { project = "Hello", filter = "FullyQualifiedName~Hello" }));

        var run = await AgentApi.StartAsync(_client, _workspaceId, task, Ct);
        run = await AgentApi.WaitAsync(_client, run.Id, Ct);
        Assert.Equal("awaiting-approval", run.Status);

        var pending = Assert.Single(await AgentApi.PendingAsync(_client, Ct));
        Assert.Equal("dotnet_test", pending.Approval.ToolName);
        Assert.Equal("Run dotnet test Hello -c Debug --filter FullyQualifiedName~Hello", pending.Approval.Summary);
        Assert.Contains("+System.Console.WriteLine(\"Hello\");", pending.Approval.Preview, StringComparison.Ordinal);

        var request = (await AgentApi.StepsAsync(_client, run.Id, Ct)).Single(s => s.Kind == "approval-requested");
        Assert.Contains("trust this project", request.Data!.Value.GetProperty("warning").GetString(), StringComparison.Ordinal);

        var cancel = await _client.PostAsync($"/api/agent/tasks/{run.Id}/cancel", null, Ct);
        Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
    }

    [Fact]
    public async Task Unsafe_command_arguments_never_reach_a_process()
    {
        var task = string.Join('\n',
            "Try tricks.",
            Call("dotnet_test", new { filter = "--logger:html;x" }),
            Call("dotnet_build", new { project = "../outside.csproj" }),
            Call("dotnet_build", new { configuration = "Debug -p:X=1" }),
            Call("npm_build", new { }));

        var run = await AgentApi.StartAsync(_client, _workspaceId, task, Ct);
        run = await AgentApi.WaitAsync(_client, run.Id, Ct, "completed", "failed");

        var results = (await AgentApi.StepsAsync(_client, run.Id, Ct)).Where(s => s.Kind == "tool-result").ToList();
        Assert.Equal(4, results.Count);
        Assert.All(results, r => Assert.Contains(r.Outcome, new[] { "failed", "blocked" }));
        Assert.Empty(await AgentApi.PendingAsync(_client, Ct));
    }
}
