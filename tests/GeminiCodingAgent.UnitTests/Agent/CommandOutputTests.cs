using GeminiCodingAgent.Application.Features.Agent.Tools;
using GeminiCodingAgent.Application.Interfaces.Processes;

namespace GeminiCodingAgent.UnitTests.Agent;

public sealed class CommandOutputTests
{
    private const string BuildOutput = """
          Determining projects to restore...
          All projects are up-to-date for restore.
        src/Api/Program.cs(12,17): error CS1002: ; expected [src/Api/Api.csproj]
        src/Api/Orders.cs(3,5): warning CS0168: The variable 'x' is declared but never used [src/Api/Api.csproj]

        Build FAILED.

        src/Api/Orders.cs(3,5): warning CS0168: The variable 'x' is declared but never used [src/Api/Api.csproj]
        src/Api/Program.cs(12,17): error CS1002: ; expected [src/Api/Api.csproj]
            1 Warning(s)
            1 Error(s)
        """;

    [Fact]
    public void Build_diagnostics_are_counted_once()
    {
        var summary = CommandOutput.Summarize(BuildOutput);

        Assert.Equal(1, summary.ErrorCount);
        Assert.Equal(1, summary.WarningCount);
        Assert.Equal("src/Api/Program.cs(12,17): error CS1002: ; expected", Assert.Single(summary.Errors));
        Assert.Null(summary.TestsPassed);
    }

    [Fact]
    public void Errors_without_a_file_are_found()
    {
        var summary = CommandOutput.Summarize("MSBUILD : error MSB1009: Project file does not exist.\nerror NU1101: Unable to find package Foo.\n");
        Assert.Equal(2, summary.ErrorCount);
    }

    [Fact]
    public void Vstest_summaries_are_added_up_per_project()
    {
        const string output = """
              Failed Shop.Tests.OrderTests.Total_includes_tax [12 ms]
              Error Message:
               Assert.Equal() Failure
            Failed!  - Failed:     1, Passed:    10, Skipped:     0, Total:    11, Duration: 1 s - Shop.Tests.dll (net10.0)
            Passed!  - Failed:     0, Passed:     5, Skipped:     2, Total:     7, Duration: 1 s - Shop.IntegrationTests.dll (net10.0)
            """;

        var summary = CommandOutput.Summarize(output);

        Assert.Equal((1, 15, 2), (summary.TestsFailed, summary.TestsPassed, summary.TestsSkipped));
        Assert.Equal("Shop.Tests.OrderTests.Total_includes_tax", Assert.Single(summary.FailedTests));
    }

    [Fact]
    public void Testing_platform_summary_is_read()
    {
        const string output = """
            failed Shop.Tests.OrderTests.Rounds (3ms)
            Test run summary: Failed! - bin/Debug/net10.0/Shop.Tests.dll (net10.0|x64)
              total: 5
              failed: 1
              succeeded: 4
              skipped: 0
              duration: 120ms
            """;

        var summary = CommandOutput.Summarize(output);

        Assert.Equal((1, 4, 0), (summary.TestsFailed, summary.TestsPassed, summary.TestsSkipped));
        Assert.Equal("Shop.Tests.OrderTests.Rounds", Assert.Single(summary.FailedTests));
    }

    [Fact]
    public void Format_puts_the_summary_first_and_hides_the_local_folder()
    {
        var root = Path.Combine(Path.GetTempPath(), "shop");
        var output = BuildOutput.Replace("src/Api/Program.cs", Path.Combine(root, "src", "Api", "Program.cs"), StringComparison.Ordinal);
        var result = new ProcessResult(1, output, string.Empty, false, false, 2500);

        var (text, data, failed) = CommandOutput.Format("dotnet build -c Debug", result, root, TimeSpan.FromMinutes(5));

        Assert.True(failed);
        Assert.StartsWith("$ dotnet build -c Debug\nExit code 1 (failed) in 2.5 s\nBuild: 1 error(s), 1 warning(s)\n", text.ReplaceLineEndings("\n"), StringComparison.Ordinal);
        Assert.DoesNotContain(root, text, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, (int?)data["errors"]);
        Assert.Equal(1, (int?)data["exitCode"]);
    }

    [Fact]
    public void A_timeout_is_a_failure_with_a_clear_message()
    {
        var result = new ProcessResult(-1, "partial", string.Empty, false, true, 300_000);
        var (text, data, failed) = CommandOutput.Format("dotnet test", result, Path.GetTempPath(), TimeSpan.FromMinutes(5));

        Assert.True(failed);
        Assert.Contains("Timed out after 5 minutes", text, StringComparison.Ordinal);
        Assert.Null(data["exitCode"]);
        Assert.True((bool?)data["timedOut"]);
    }
}
