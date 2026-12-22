using System.Text.Json.Nodes;
using GeminiCodingAgent.Application.Features.Agent;
using GeminiCodingAgent.Application.Features.Agent.Tools;
using GeminiCodingAgent.Application.Features.Workspaces;
using GeminiCodingAgent.Application.Interfaces.FileSystem;
using GeminiCodingAgent.Application.Interfaces.Persistence;
using GeminiCodingAgent.Application.Interfaces.Processes;
using GeminiCodingAgent.Application.Options;
using GeminiCodingAgent.Application.Security;
using GeminiCodingAgent.Domain.Entities;
using GeminiCodingAgent.Infrastructure.FileSystem;
using GeminiCodingAgent.UnitTests.Security;
using NSubstitute;

namespace GeminiCodingAgent.UnitTests.Agent;

/// <summary>Spec §6.4.1: each tool maps to one fixed command and accepts only checked values.</summary>
public sealed class CommandToolProviderTests : IDisposable
{
    private readonly TempWorkspace _ws = new();
    private readonly Workspace _workspace;
    private readonly CommandToolProvider _commands;

    public CommandToolProviderTests()
    {
        _workspace = new Workspace(Guid.NewGuid(), "demo", _ws.Root, [], DateTime.UtcNow);
        _ws.Write("src/Api/Api.csproj", "<Project />");
        _ws.Write("Shop.slnx", "<Solution />");
        _ws.Write("web/package.json", "{}");
        _ws.Write("src/Api/Program.cs", "class P {}");

        var options = Microsoft.Extensions.Options.Options.Create(new WorkspaceOptions());
        var fileSystem = new LocalFileSystem();
        var secrets = new SecretFileFilter(options);
        var guard = new PathGuard(fileSystem, secrets, options);
        var workspaces = new WorkspaceManager(Substitute.For<IWorkspaceRepository>(), Substitute.For<IUnitOfWork>(), fileSystem, secrets, TimeProvider.System);
        var changeSets = new ChangeSetManager(
            Substitute.For<IFileChangeSetRepository>(), Substitute.For<IAgentRunRepository>(), workspaces, fileSystem,
            Substitute.For<ISnapshotStore>(), guard, Substitute.For<IUnitOfWork>(), TimeProvider.System);
        _commands = new CommandToolProvider(
            workspaces, Substitute.For<IProcessRunner>(), fileSystem, guard, changeSets, Microsoft.Extensions.Options.Options.Create(new AgentOptions()));
    }

    public void Dispose() => _ws.Dispose();

    private CommandPlan Plan(string tool, string json = "{}") => _commands.Plan(tool, JsonNode.Parse(json)!.AsObject(), _workspace);

    [Fact]
    public void Build_uses_fixed_arguments()
    {
        var plan = Plan("dotnet_build", """{"project":"src/Api/Api.csproj","configuration":"release","no_restore":true}""");

        Assert.Equal("dotnet", plan.Executable);
        Assert.Equal(["build", "src/Api/Api.csproj", "-c", "Release", "--no-restore", "-nologo"], plan.Arguments);
        Assert.Equal(_ws.Root, plan.WorkingDirectory);
    }

    [Fact]
    public void Test_passes_the_filter_as_one_argument()
    {
        var plan = Plan("dotnet_test", """{"filter":"FullyQualifiedName~Orders & Category!=Slow","no_build":true}""");
        Assert.Equal(["test", "-c", "Debug", "--no-build", "--filter", "FullyQualifiedName~Orders & Category!=Slow"], plan.Arguments);
    }

    [Theory]
    [InlineData("--logger:html")]
    [InlineData("Name~A; rm -rf /")]
    [InlineData("Name~`whoami`")]
    [InlineData("Name~$(id)")]
    [InlineData("Name~\"a\"")]
    public void Unsafe_filters_are_refused(string filter) =>
        Assert.Throws<ToolException>(() => CommandToolProvider.Filter(filter));

    [Theory]
    [InlineData("""{"configuration":"Debug;rm"}""")]
    [InlineData("""{"project":"src/Api/Program.cs"}""")]
    [InlineData("""{"project":"src/Missing.csproj"}""")]
    public void Invalid_values_are_tool_errors(string json) =>
        Assert.Throws<ToolException>(() => Plan("dotnet_build", json));

    [Theory]
    [InlineData("../other/Other.csproj")]
    [InlineData("bin/Other.csproj")]
    [InlineData("-p:Foo=bar")]
    public void Projects_outside_or_excluded_are_blocked(string project) =>
        Assert.ThrowsAny<Exception>(() => Plan("dotnet_test", new JsonObject { ["project"] = project }.ToJsonString()));

    [Fact]
    public void A_folder_or_solution_can_be_the_project()
    {
        Assert.Equal(["restore", "src/Api"], Plan("dotnet_restore", """{"project":"src/Api"}""").Arguments);
        Assert.Equal(["format", "Shop.slnx", "--verify-no-changes"], Plan("dotnet_format", """{"project":"Shop.slnx","verify_no_changes":true}""").Arguments);
    }

    [Fact]
    public void Npm_never_runs_install_scripts_and_runs_in_the_package_folder()
    {
        var install = Plan("npm_install", """{"path":"web"}""");
        Assert.Equal(["install", "--ignore-scripts"], install.Arguments);
        Assert.Equal(Path.Combine(_ws.Root, "web"), install.WorkingDirectory);
        Assert.Equal(["ci", "--ignore-scripts"], Plan("npm_ci", """{"path":"web"}""").Arguments);
        Assert.Equal(["test", "--", "--watch=false"], Plan("npm_test", """{"path":"web"}""").Arguments);
        Assert.Equal(["run", "build"], Plan("npm_build", """{"path":"web"}""").Arguments);
    }

    [Fact]
    public void Npm_needs_a_package_json() =>
        Assert.Contains("no package.json", Assert.Throws<ToolException>(() => Plan("npm_build")).Message, StringComparison.Ordinal);

    [Fact]
    public void Every_command_tool_needs_approval_by_default() =>
        Assert.All(_commands.GetTools(), t => Assert.Equal(GeminiCodingAgent.Domain.Enums.ToolPolicy.RequireApproval, ToolPolicyManager.DefaultFor(t.Risk)));
}
