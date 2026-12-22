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
}
