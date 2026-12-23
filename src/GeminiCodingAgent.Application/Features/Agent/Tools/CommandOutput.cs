using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using GeminiCodingAgent.Application.Interfaces.Processes;

namespace GeminiCodingAgent.Application.Features.Agent.Tools;

/// <summary>Build diagnostics and test counts read from command output.</summary>
public sealed record CommandSummary(
    IReadOnlyList<string> Errors,
    int ErrorCount,
    int WarningCount,
    int? TestsPassed,
    int? TestsFailed,
    int? TestsSkipped,
    IReadOnlyList<string> FailedTests);

/// <summary>
/// Turns raw command output into what the model needs first: the exit code, the compiler errors and the
/// failed tests, then the output itself. The summary comes first so it survives truncation (head + tail).
/// </summary>
public static partial class CommandOutput
{
    private const int MaxListed = 50;

    public static CommandSummary Summarize(string output)
    {
        var errors = new List<string>();
        var seenErrors = new HashSet<string>(StringComparer.Ordinal);
        var warnings = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match m in Diagnostic().Matches(output))
        {
            // MSBuild repeats every diagnostic in its final summary; count each once.
            var text = m.Groups["text"].Value.Trim();
            if (m.Groups["severity"].Value.Equals("error", StringComparison.OrdinalIgnoreCase))
            {
                if (seenErrors.Add(text) && errors.Count < MaxListed)
                {
                    errors.Add(text);
                }
            }
            else
            {
                warnings.Add(text);
            }
        }

        int? passed = null, failed = null, skipped = null;

        // VSTest prints one line per test project: "Failed!  - Failed: 1, Passed: 168, Skipped: 2, Total: 171".
        foreach (Match m in VsTestSummary().Matches(output))
        {
            failed = (failed ?? 0) + Int(m, "failed");
            passed = (passed ?? 0) + Int(m, "passed");
            skipped = (skipped ?? 0) + Int(m, "skipped");
        }

        // Microsoft.Testing.Platform: "failed: 1", "succeeded: 4", "skipped: 0" after "Test run summary".
        if (passed is null && output.Contains("Test run summary", StringComparison.Ordinal))
        {
            failed = Sum(MtpCount("failed").Matches(output));
            passed = Sum(MtpCount("succeeded").Matches(output));
            skipped = Sum(MtpCount("skipped").Matches(output));
        }

        var failedTests = FailedTest().Matches(output)
            .Select(m => m.Groups["name"].Value)
            .Distinct(StringComparer.Ordinal)
            .Take(MaxListed)
            .ToList();

        return new CommandSummary(errors, seenErrors.Count, warnings.Count, passed, failed, skipped, failedTests);
    }

    /// <summary>The text sent to the model: summary first, then the (root-relative) output.</summary>
    public static (string Text, JsonObject Data, bool Failed) Format(
        string commandLine, ProcessResult result, string workspaceRoot, TimeSpan timeout, string? containerRoot = null)
    {
        var output = Relativize(Combine(result), workspaceRoot);
        if (containerRoot is not null)
        {
            output = output.Replace(containerRoot + "/", string.Empty, StringComparison.Ordinal);
        }

        var summary = Summarize(output);
        var failed = result.TimedOut || result.ExitCode != 0;

        var text = new StringBuilder();
        text.Append("$ ").AppendLine(commandLine);
        if (result.TimedOut)
        {
            text.Append(CultureInfo.InvariantCulture, $"Timed out after {timeout.TotalMinutes:0.#} minutes; the process and its children were stopped.")
                .AppendLine();
        }
        else
        {
            text.Append(CultureInfo.InvariantCulture, $"Exit code {result.ExitCode} ({(failed ? "failed" : "succeeded")}) in {result.DurationMs / 1000.0:0.0} s")
                .AppendLine();
        }

        if (summary.ErrorCount > 0 || summary.WarningCount > 0)
        {
            text.Append(CultureInfo.InvariantCulture, $"Build: {summary.ErrorCount} error(s), {summary.WarningCount} warning(s)").AppendLine();
            foreach (var error in summary.Errors)
            {
                text.Append("  ").AppendLine(error);
            }
        }

        if (summary.TestsPassed is not null)
        {
            text.Append(CultureInfo.InvariantCulture,
                $"Tests: {summary.TestsFailed} failed, {summary.TestsPassed} passed, {summary.TestsSkipped} skipped").AppendLine();
            foreach (var name in summary.FailedTests)
            {
                text.Append("  failed: ").AppendLine(name);
            }
        }

        if (result.OutputTruncated)
        {
            text.AppendLine("(The output was longer than 1 MB; the rest was not captured.)");
        }

        text.AppendLine().AppendLine("Output:").Append(output.Length == 0 ? "(no output)" : output);

        var data = new JsonObject
        {
            ["command"] = commandLine,
            ["exitCode"] = result.TimedOut ? null : result.ExitCode,
            ["timedOut"] = result.TimedOut,
            ["durationMs"] = result.DurationMs,
            ["errors"] = summary.ErrorCount,
            ["warnings"] = summary.WarningCount,
            ["testsPassed"] = summary.TestsPassed,
            ["testsFailed"] = summary.TestsFailed,
            ["testsSkipped"] = summary.TestsSkipped,
        };
        return (text.ToString(), data, failed);
    }

    /// <summary>Shows paths relative to the workspace: shorter for the model, and no local folder names.</summary>
    public static string Relativize(string output, string workspaceRoot)
    {
        var root = Path.TrimEndingDirectorySeparator(workspaceRoot);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return output
            .Replace(root + Path.DirectorySeparatorChar, string.Empty, comparison)
            .Replace(root + Path.AltDirectorySeparatorChar, string.Empty, comparison)
            .Replace(root, ".", comparison);
    }

    private static string Combine(ProcessResult result)
    {
        var stdout = result.StandardOutput.TrimEnd();
        var stderr = result.StandardError.TrimEnd();
        return stderr.Length == 0 ? stdout : stdout.Length == 0 ? stderr : $"{stdout}\n--- stderr ---\n{stderr}";
    }

    private static int Int(Match m, string group) =>
        m.Groups[group].Success ? int.Parse(m.Groups[group].Value, CultureInfo.InvariantCulture) : 0;

    private static int Sum(MatchCollection matches) =>
        matches.Sum(m => int.Parse(m.Groups["n"].Value, CultureInfo.InvariantCulture));

    private static Regex MtpCount(string name) =>
        new($@"^\s*{name}:\s*(?<n>\d+)\s*$", RegexOptions.Multiline | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    // "src/A.cs(3,5): error CS1002: ; expected [src/App.csproj]" or "error NU1101: Unable to find package X".
    [GeneratedRegex(@"^(?<text>(?:[^\r\n]*?\(\d+(?:,\d+){0,3}\)\s*:\s*|[^\r\n:]*:\s*)?(?<severity>error|warning)\s+[A-Za-z]+\d+\s*:[^\r\n]*?)(?:\s+\[[^\]\r\n]+\])?\r?$",
        RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 2000)]
    private static partial Regex Diagnostic();

    [GeneratedRegex(@"^\s*(?:Passed|Failed)!\s*-\s*Failed:\s*(?<failed>\d+),\s*Passed:\s*(?<passed>\d+),\s*Skipped:\s*(?<skipped>\d+)",
        RegexOptions.Multiline | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 2000)]
    private static partial Regex VsTestSummary();

    // "  Failed Ns.Class.Method [12 ms]" (VSTest) or "failed Ns.Class.Method (3ms)" (Testing Platform). The name must contain a dot.
    [GeneratedRegex(@"^\s*[Ff]ailed\s+(?<name>[A-Za-z_][^\s\[(]*\.[^\s\[(]+)",
        RegexOptions.Multiline | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 2000)]
    private static partial Regex FailedTest();
}
