using System.Text;
using System.Text.Json.Nodes;
using GeminiCodingAgent.Application.Common;
using GeminiCodingAgent.Application.Features.Workspaces;
using GeminiCodingAgent.Application.Interfaces.Processes;
using GeminiCodingAgent.Application.Security;
using GeminiCodingAgent.Domain.Entities;
using GeminiCodingAgent.Domain.Enums;

namespace GeminiCodingAgent.Application.Features.Agent.Tools;

/// <summary>
/// Read-only git tools (spec §6.4.1, §6.5). Each one runs git with fixed arguments: nothing can commit,
/// push, reset, check out or delete. Secret and excluded files are removed from the output.
/// </summary>
public sealed class GitToolProvider(WorkspaceManager workspaces, IProcessRunner processes, PathGuard guard, SecretFileFilter secrets)
    : IToolProvider
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

    private static readonly IReadOnlyList<ToolDefinition> Definitions =
    [
        new("git_status", "Shows the current branch and changed, staged and untracked files.", ToolRiskLevel.Read, []),
        new("git_diff", "Shows uncommitted changes as a unified diff.", ToolRiskLevel.Read,
            [
                new("staged", "boolean", "Show staged changes instead of unstaged ones. Default false.", Required: false),
                new("path", "string", "Only show changes for this file or folder.", Required: false),
            ]),
        new("git_log", "Shows recent commits (hash, date, author, subject).", ToolRiskLevel.Read,
            [new("count", "integer", "Number of commits, 1-100. Default 20.", Required: false)]),
        new("git_branch_list", "Lists local and remote branches; the current one is marked with *.", ToolRiskLevel.Read, []),
    ];

    /// <summary>
    /// Options placed before every command. They stop repository settings from running programs
    /// (fsmonitor, external diff, text conversion) and keep output plain.
    /// </summary>
    private static readonly string[] SafeOptions =
    [
        "--no-pager",
        "-c", "core.fsmonitor=false",
        "-c", "core.quotePath=false",
        "-c", "color.ui=false",
    ];

    public IReadOnlyList<ToolDefinition> GetTools() => Definitions;

    public Task<ToolPreview> PreviewAsync(ToolInvocation invocation, ToolExecutionContext context, CancellationToken ct) =>
        Task.FromResult(new ToolPreview($"Run git ({invocation.Name.Replace("git_", string.Empty, StringComparison.Ordinal)})", null));

    public async Task<ToolResult> ExecuteAsync(ToolInvocation invocation, ToolExecutionContext context, CancellationToken ct)
    {
        var workspace = await workspaces.GetOwnedAsync(context.UserId, context.WorkspaceId, ct);
        var args = invocation.Arguments;
        switch (invocation.Name)
        {
            case "git_status":
            {
                var output = await RunAsync(workspace, ["status", "--porcelain=v2", "--branch"], ct);
                return new ToolResult(Empty(FilterStatus(output, workspace), "Nothing to report: the working tree is clean."));
            }

            case "git_diff":
            {
                List<string> command = ["diff", "--no-ext-diff", "--no-textconv"];
                if (args.OptionalBool("staged"))
                {
                    command.Add("--staged");
                }

                if (args.OptionalString("path") is { Length: > 0 } path)
                {
                    var resolved = guard.Resolve(workspace.RootPath, workspace.ExcludedDirectories, path, PathAccess.Browse);
                    command.Add("--");
                    command.Add(resolved.RelativePath.Length == 0 ? "." : resolved.RelativePath);
                }

                var output = await RunAsync(workspace, command, ct);
                return new ToolResult(Empty(FilterDiff(output, workspace), "No changes."));
            }

            case "git_log":
            {
                var count = Math.Clamp(args.OptionalInt("count") ?? 20, 1, 100);
                var output = await RunAsync(
                    workspace, ["log", $"-n{count}", "--no-decorate", "--date=short", "--format=%h %ad %an: %s"], ct);
                return new ToolResult(Empty(output, "No commits yet."));
            }

            case "git_branch_list":
                return new ToolResult(Empty(await RunAsync(workspace, ["branch", "--list", "--all"], ct), "No branches yet."));

            default:
                throw new ToolException($"Unknown tool '{invocation.Name}'.");
        }
    }

    /// <summary>Drops status lines for secret or excluded files (porcelain v2 format).</summary>
    internal string FilterStatus(string output, Workspace workspace)
    {
        var kept = new StringBuilder();
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var paths = StatusPaths(line);
            if (paths.Any(p => IsHidden(p, workspace)))
            {
                continue;
            }

            kept.Append(line.TrimEnd('\r')).Append('\n');
        }

        return kept.ToString();
    }

    /// <summary>Replaces the diff of each secret or excluded file with a one-line note.</summary>
    internal string FilterDiff(string output, Workspace workspace)
    {
        var result = new StringBuilder();
        foreach (var section in SplitDiffSections(output))
        {
            var hidden = DiffPaths(section).FirstOrDefault(p => IsHidden(p, workspace));
            if (hidden is null)
            {
                result.Append(section);
            }
            else
            {
                result.Append("[diff of ").Append(hidden).Append(" hidden: protected file]\n");
            }
        }

        return result.ToString();
    }

    private static IEnumerable<string> SplitDiffSections(string output)
    {
        var start = 0;
        while (start < output.Length)
        {
            var next = output.IndexOf("\ndiff --git ", start + 1, StringComparison.Ordinal);
            var end = next < 0 ? output.Length : next + 1;
            yield return output[start..end];
            start = end;
        }
    }

    private static IEnumerable<string> DiffPaths(string section)
    {
        foreach (var raw in section.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.StartsWith("--- a/", StringComparison.Ordinal) || line.StartsWith("+++ b/", StringComparison.Ordinal))
            {
                yield return line[6..];
            }
            else if (line.StartsWith("rename from ", StringComparison.Ordinal) || line.StartsWith("rename to ", StringComparison.Ordinal)
                || line.StartsWith("copy from ", StringComparison.Ordinal) || line.StartsWith("copy to ", StringComparison.Ordinal))
            {
                yield return line[(line.IndexOf(' ', line.IndexOf(' ', StringComparison.Ordinal) + 1) + 1)..];
            }
            else if (line.StartsWith("diff --git a/", StringComparison.Ordinal))
            {
                // "diff --git a/<p> b/<p>": exact when both sides are the same path (binary files have no ---/+++ lines).
                var rest = line[13..];
                var half = (rest.Length - 3) / 2;
                if (rest.Length > 3 && rest.Length % 2 == 1 && rest.AsSpan(half, 3).SequenceEqual(" b/"))
                {
                    yield return rest[..half];
                }
            }
        }
    }

    private static IEnumerable<string> StatusPaths(string line)
    {
        // 1 XY sub mH mI mW hH hI <path>
        // 2 XY sub mH mI mW hH hI Xscore <path>\t<origPath>
        // u XY sub m1 m2 m3 mW h1 h2 h3 <path>
        // ? <path> / ! <path>
        var trimmed = line.TrimEnd('\r');
        string? rest = trimmed.Length < 2 ? null : trimmed[0] switch
        {
            '1' => FieldsAfter(trimmed, 8),
            '2' => FieldsAfter(trimmed, 9),
            'u' => FieldsAfter(trimmed, 10),
            '?' or '!' => trimmed[2..],
            _ => null,
        };
        return rest is null ? [] : rest.Split('\t');
    }

    private static string? FieldsAfter(string line, int fields)
    {
        var index = 0;
        for (var i = 0; i < fields; i++)
        {
            index = line.IndexOf(' ', index);
            if (index < 0)
            {
                return null;
            }

            index++;
        }

        return line[index..];
    }

    private bool IsHidden(string relativePath, Workspace workspace)
    {
        var path = relativePath.Trim().Trim('"');
        if (secrets.IsSecret(path))
        {
            return true;
        }

        var exclusions = guard.BuildExclusions(workspace.ExcludedDirectories);
        return path.Split('/').SkipLast(1).Any(exclusions.Contains);
    }

    private static string Empty(string output, string message) => string.IsNullOrWhiteSpace(output) ? message : output;

    private async Task<string> RunAsync(Workspace workspace, IReadOnlyList<string> command, CancellationToken ct)
    {
        ProcessResult result;
        try
        {
            result = await processes.RunAsync(
                new ProcessSpec("git", [.. SafeOptions, .. command], workspace.RootPath)
                {
                    Timeout = Timeout,
                    Environment = new Dictionary<string, string>
                    {
                        ["GIT_TERMINAL_PROMPT"] = "0",
                        ["GIT_OPTIONAL_LOCKS"] = "0",
                    },
                },
                ct);
        }
        catch (ProcessStartException)
        {
            throw new ToolException("git is not installed or not on the PATH.");
        }

        if (result.TimedOut)
        {
            throw new ToolException("git did not finish in time.");
        }

        if (result.ExitCode != 0)
        {
            var error = result.StandardError.Trim();
            if (error.Contains("not a git repository", StringComparison.OrdinalIgnoreCase))
            {
                throw new ToolException("This workspace is not a git repository.");
            }

            throw new ToolException($"git failed (exit code {result.ExitCode}): {Truncate(error, 1000)}");
        }

        return result.OutputTruncated ? result.StandardOutput + "\n[output truncated]" : result.StandardOutput;
    }

    private static string Truncate(string text, int max) => text.Length <= max ? text : text[..max] + "…";
}
