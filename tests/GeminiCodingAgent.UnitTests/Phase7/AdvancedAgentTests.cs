using GeminiCodingAgent.Application.Features.Agent;
using GeminiCodingAgent.Application.Features.Agent.Runtime;
using GeminiCodingAgent.Application.Features.Agent.Tools;
using GeminiCodingAgent.Application.Features.Usage;
using GeminiCodingAgent.Application.Interfaces.Persistence;
using GeminiCodingAgent.Application.Interfaces.Processes;
using GeminiCodingAgent.Application.Options;
using GeminiCodingAgent.Domain.Enums;
using NSubstitute;

namespace GeminiCodingAgent.UnitTests.Phase7;

public sealed class PlanTests
{
    [Fact]
    public void Checklists_are_parsed_with_their_status()
    {
        var items = PlanToolProvider.Parse("""
            - [x] Read the controller
            - [>] Add validation
            * [ ] Write tests

            3. Run the tests
            """);

        Assert.Equal(
            [("Read the controller", "done"), ("Add validation", "in-progress"), ("Write tests", "pending"), ("Run the tests", "pending")],
            items.Select(i => (i.Text, i.Status)));
        Assert.Equal("- [x] Read the controller\n- [>] Add validation\n- [ ] Write tests\n- [ ] Run the tests", PlanToolProvider.Format(items));
    }

    [Fact]
    public void Empty_or_missing_plans_have_no_items()
    {
        Assert.Empty(PlanToolProvider.Parse(null));
        Assert.Empty(PlanToolProvider.Parse("  \n\n"));
    }
}

public sealed class ProfileTests
{
    private static ToolDefinition Tool(ToolRiskLevel risk) => new("t", "d", risk, []);

    [Fact]
    public void The_reviewer_may_only_use_read_tools()
    {
        var reviewer = AgentProfiles.Get("reviewer");

        Assert.True(reviewer.Allows(Tool(ToolRiskLevel.Read)));
        Assert.False(reviewer.Allows(Tool(ToolRiskLevel.Write)));
        Assert.False(reviewer.Allows(Tool(ToolRiskLevel.Overwrite)));
        Assert.False(reviewer.Allows(Tool(ToolRiskLevel.Execute)));
        Assert.True(AgentProfiles.Get("tester").Allows(Tool(ToolRiskLevel.Execute)));
    }

    [Fact]
    public void Unknown_profiles_are_rejected_and_missing_ones_default_to_general()
    {
        Assert.Equal("general", AgentProfiles.Normalize(null));
        Assert.Equal("reviewer", AgentProfiles.Normalize(" Reviewer "));
        Assert.Throws<GeminiCodingAgent.Application.Common.RequestValidationException>(() => AgentProfiles.Normalize("hacker"));
    }

    [Fact]
    public void Profile_instructions_are_appended_to_the_system_prompt()
    {
        var prompts = new SystemPromptProvider();

        var general = prompts.Build("Shop", "Windows");
        var reviewer = prompts.Build("Shop", "Windows", AgentProfiles.Get("reviewer").Instructions);

        Assert.DoesNotContain("Your role in this run", general, StringComparison.Ordinal);
        Assert.Contains("update_plan", general, StringComparison.Ordinal);
        Assert.StartsWith(general.TrimEnd(), reviewer, StringComparison.Ordinal);
        Assert.Contains("code reviewer", reviewer, StringComparison.Ordinal);
    }
}

public sealed class ContainerIsolationTests
{
    [Fact]
    public void Commands_are_wrapped_in_a_locked_down_docker_run()
    {
        var root = Path.Combine(Path.GetTempPath(), "shop");
        var plan = new CommandPlan("dotnet", ["build", "src/Api/Api.csproj"], root, "dotnet build src/Api/Api.csproj");
        var env = new Dictionary<string, string> { ["DOTNET_NOLOGO"] = "1" };

        var spec = CommandToolProvider.ContainerSpec(plan, root, env, "gca-test", new ContainerOptions { Network = "none" });

        Assert.Equal("docker", spec.Executable);
        var args = spec.Arguments.ToList();
        Assert.Equal(["run", "--rm", "--name", "gca-test"], args[..4]);
        Assert.Equal("none", args[args.IndexOf("--network") + 1]);
        Assert.Equal("ALL", args[args.IndexOf("--cap-drop") + 1]);
        Assert.Contains("no-new-privileges", args);
        Assert.Contains($"{root}:/workspace", args);
        Assert.Equal("/workspace", args[args.IndexOf("--workdir") + 1]);
        Assert.Contains("DOTNET_NOLOGO=1", args);
        Assert.Contains("gca-nuget-cache:/root/.nuget/packages", args);
        Assert.Equal(["mcr.microsoft.com/dotnet/sdk:10.0", "dotnet", "build", "src/Api/Api.csproj"], args[^4..]);
    }

    [Fact]
    public void Npm_runs_in_the_node_image_in_the_package_folder()
    {
        var root = Path.Combine(Path.GetTempPath(), "shop");
        var plan = new CommandPlan("npm", ["run", "build"], Path.Combine(root, "web", "ui"), "npm run build");

        var spec = CommandToolProvider.ContainerSpec(plan, root, new Dictionary<string, string>(), "gca-x", new ContainerOptions());

        var args = spec.Arguments.ToList();
        Assert.Equal("/workspace/web/ui", args[args.IndexOf("--workdir") + 1]);
        Assert.DoesNotContain(args, a => a.Contains("nuget", StringComparison.Ordinal));
        Assert.Equal(["node:22", "npm", "run", "build"], args[^4..]);
    }

    [Fact]
    public void Container_paths_are_shown_relative_to_the_workspace()
    {
        var result = new ProcessResult(1, "/workspace/src/A.cs(3,5): error CS1002: ; expected", string.Empty, OutputTruncated: false, TimedOut: false, DurationMs: 1000);

        var (text, _, failed) = CommandOutput.Format("dotnet build", result, Path.Combine(Path.GetTempPath(), "shop"), TimeSpan.FromMinutes(5), "/workspace");

        Assert.True(failed);
        Assert.Contains("src/A.cs(3,5): error CS1002", text, StringComparison.Ordinal);
        Assert.DoesNotContain("/workspace/", text, StringComparison.Ordinal);
    }
}

public sealed class UsageManagerTests
{
    [Fact]
    public async Task Every_day_is_listed_and_totals_are_grouped()
    {
        var repo = Substitute.For<IAIUsageRepository>();
        var day1 = new DateOnly(2026, 12, 20);
        var day3 = new DateOnly(2026, 12, 22);
        repo.GetDailyAsync(Arg.Any<Guid>(), Arg.Any<DateTime>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>()).Returns(
        [
            new UsageRow(day1, "gemini-helium", "chat", 2, 1000, 200, 0, 0.01m),
            new UsageRow(day3, "gemini-embedding-2", "embedding", 1, 5000, 0, 0, null),
            new UsageRow(day3, "gemini-helium", "agent", 3, 3000, 300, 100, 0.02m),
        ]);
        var time = Substitute.For<TimeProvider>();
        time.GetUtcNow().Returns(new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero));
        var manager = new UsageManager(repo, time);

        var summary = await manager.GetSummaryAsync(Guid.NewGuid(), day1, null, TestContext.Current.CancellationToken);

        Assert.Equal([day1, day1.AddDays(1), day3], summary.Days.Select(d => d.Day));
        Assert.Equal(0, summary.Days[1].Calls);
        Assert.Equal(6, summary.Totals.Calls);
        Assert.Equal(0.03m, summary.Totals.CostUsd);
        Assert.Equal("gemini-helium", summary.Models[0].Name);
        Assert.Equal(5, summary.Models[0].Calls);
        Assert.Null(summary.Models.Single(m => m.Name == "gemini-embedding-2").CostUsd);
        Assert.Equal(["agent", "chat", "embedding"], summary.Operations.Select(o => o.Name));
        await repo.Received().GetDailyAsync(
            Arg.Any<Guid>(), new DateTime(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc), new DateTime(2026, 12, 23, 0, 0, 0, DateTimeKind.Utc),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Ranges_are_validated()
    {
        var manager = new UsageManager(Substitute.For<IAIUsageRepository>(), TimeProvider.System);
        var ct = TestContext.Current.CancellationToken;

        await Assert.ThrowsAsync<GeminiCodingAgent.Application.Common.RequestValidationException>(
            () => manager.GetSummaryAsync(Guid.NewGuid(), new DateOnly(2026, 2, 1), new DateOnly(2026, 1, 1), ct));
        await Assert.ThrowsAsync<GeminiCodingAgent.Application.Common.RequestValidationException>(
            () => manager.GetSummaryAsync(Guid.NewGuid(), new DateOnly(2024, 1, 1), new DateOnly(2026, 1, 1), ct));
    }
}
