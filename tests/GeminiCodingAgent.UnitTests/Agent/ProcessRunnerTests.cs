using GeminiCodingAgent.Application.Interfaces.Processes;
using GeminiCodingAgent.Infrastructure.Processes;

namespace GeminiCodingAgent.UnitTests.Agent;

public sealed class ProcessRunnerTests
{
    [Fact]
    public void Secret_looking_environment_variables_are_removed()
    {
        var env = new Dictionary<string, string?>
        {
            ["PATH"] = "/bin",
            ["Gemini__ApiKey"] = "k",
            ["GITHUB_TOKEN"] = "t",
            ["DB_PASSWORD"] = "p",
            ["AWS_SECRET_ACCESS_KEY"] = "s",
            ["ConnectionStrings__Default"] = "c",
            ["HOME"] = "/home/me",
        };

        ProcessRunner.ScrubEnvironment(env);

        Assert.Equal(["HOME", "PATH"], env.Keys.Order());
    }

    [Fact]
    public async Task Missing_program_is_reported()
    {
        var runner = new ProcessRunner();
        await Assert.ThrowsAsync<ProcessStartException>(() => runner.RunAsync(
            new ProcessSpec("definitely-not-a-real-program-xyz", [], Path.GetTempPath()), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Arguments_are_passed_without_a_shell()
    {
        var runner = new ProcessRunner();
        var result = await runner.RunAsync(
            new ProcessSpec("dotnet", ["--version", "&&", "echo", "injected"], Path.GetTempPath()), TestContext.Current.CancellationToken);

        Assert.DoesNotContain("injected", result.StandardOutput, StringComparison.Ordinal);
    }

    [Fact]
    public void Windows_finds_cmd_files_on_path()
    {
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.Combine("C:\\node", "npm.cmd"), Path.Combine("C:\\dotnet", "dotnet.exe") };

        Assert.Equal(Path.Combine("C:\\node", "npm.cmd"), ProcessRunner.ResolveExecutable("npm", "C:\\dotnet;C:\\node", true, files.Contains));
        Assert.Equal(Path.Combine("C:\\dotnet", "dotnet.exe"), ProcessRunner.ResolveExecutable("dotnet", "C:\\dotnet;C:\\node", true, files.Contains));
        Assert.Null(ProcessRunner.ResolveExecutable("missing", "C:\\dotnet", true, files.Contains));
        Assert.Equal("npm", ProcessRunner.ResolveExecutable("npm", "/usr/bin", false, _ => false));
    }

    [Fact]
    public async Task A_timeout_stops_the_process()
    {
        var runner = new ProcessRunner();
        var spec = OperatingSystem.IsWindows()
            ? new ProcessSpec("ping", ["-n", "60", "127.0.0.1"], Path.GetTempPath())
            : new ProcessSpec("sleep", ["60"], Path.GetTempPath());

        var result = await runner.RunAsync(spec with { Timeout = TimeSpan.FromSeconds(1) }, TestContext.Current.CancellationToken);

        Assert.True(result.TimedOut);
        Assert.True(result.DurationMs < 30_000);
    }

    [Fact]
    public async Task Cancelling_stops_the_process()
    {
        var runner = new ProcessRunner();
        var spec = OperatingSystem.IsWindows()
            ? new ProcessSpec("ping", ["-n", "60", "127.0.0.1"], Path.GetTempPath())
            : new ProcessSpec("sleep", ["60"], Path.GetTempPath());
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(1));

        var started = DateTime.UtcNow;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runner.RunAsync(spec, cts.Token));
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(30));
    }
}
