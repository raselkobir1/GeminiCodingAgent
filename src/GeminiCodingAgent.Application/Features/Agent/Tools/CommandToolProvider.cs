using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using GeminiCodingAgent.Application.Features.Workspaces;
using GeminiCodingAgent.Application.Interfaces.FileSystem;
using GeminiCodingAgent.Application.Interfaces.Processes;
using GeminiCodingAgent.Application.Options;
using GeminiCodingAgent.Application.Security;
using GeminiCodingAgent.Domain.Entities;
using GeminiCodingAgent.Domain.Enums;
using Microsoft.Extensions.Options;

namespace GeminiCodingAgent.Application.Features.Agent.Tools;

/// <summary>A command built from a tool call: program, arguments and working folder. Never a command line.</summary>
public sealed record CommandPlan(string Executable, IReadOnlyList<string> Arguments, string WorkingDirectory, string Display);

/// <summary>
/// Build, test and package commands (spec §6.4). Each tool maps to one fixed command; the model can only
/// fill in checked values (a project path inside the workspace, a configuration, a test filter). There is
/// no way to run any other program or pass any other option.
/// </summary>
public sealed partial class CommandToolProvider(
    WorkspaceManager workspaces,
    IProcessRunner processes,
    IFileSystem fileSystem,
    PathGuard guard,
    IRunDiffSource runDiffs,
    IOptions<AgentOptions> options) : IToolProvider
{
    /// <summary>Shown before every command (spec §13.4): the allowlist limits commands, not the code they run.</summary>
    public const string TrustWarning =
        "This runs code from the workspace: build targets, tests or package scripts, including any changes the agent made in this run. " +
        "Approve only if you trust this project. Review the changes below first.";

    private static readonly string[] ProjectExtensions = [".csproj", ".fsproj", ".vbproj", ".sln", ".slnx"];

    private static readonly ToolParameter ProjectParameter = new(
        "project", "string", "Project or solution file (.csproj, .sln, .slnx), or a folder, relative to the workspace root. Default: the workspace root.",
        Required: false);

    private static readonly ToolParameter ConfigurationParameter = new(
        "configuration", "string", "Debug or Release. Default Debug.", Required: false);

    private static readonly ToolParameter NpmPathParameter = new(
        "path", "string", "Folder containing package.json, relative to the workspace root. Default: the workspace root.", Required: false);

    private static readonly IReadOnlyList<ToolDefinition> Definitions =
    [
        new("dotnet_build", "Builds a .NET project or solution and reports compiler errors and warnings.", ToolRiskLevel.Execute,
            [ProjectParameter, ConfigurationParameter, new("no_restore", "boolean", "Skip package restore. Default false.", Required: false)]),
        new("dotnet_test", "Runs .NET tests and reports passed, failed and skipped tests.", ToolRiskLevel.Execute,
            [
                ProjectParameter,
                ConfigurationParameter,
                new("filter", "string", "Test filter expression, e.g. FullyQualifiedName~OrderTests.", Required: false),
                new("no_build", "boolean", "Use the existing build. Default false.", Required: false),
                new("no_restore", "boolean", "Skip package restore. Default false.", Required: false),
            ]),
        new("dotnet_restore", "Restores the NuGet packages of a .NET project or solution.", ToolRiskLevel.Execute, [ProjectParameter]),
        new("dotnet_format", "Formats code with dotnet format, or only checks formatting.", ToolRiskLevel.Execute,
            [ProjectParameter, new("verify_no_changes", "boolean", "Only check; do not change files. Default false.", Required: false)]),
        new("npm_ci", "Installs npm packages exactly as in package-lock.json (install scripts are not run).", ToolRiskLevel.Execute,
            [NpmPathParameter]),
        new("npm_install", "Installs the npm packages listed in package.json (install scripts are not run; no new packages can be added).",
            ToolRiskLevel.Execute, [NpmPathParameter]),
        new("npm_build", "Runs the build script of package.json (npm run build).", ToolRiskLevel.Execute, [NpmPathParameter]),
        new("npm_test", "Runs the test script of package.json once, without watch mode.", ToolRiskLevel.Execute, [NpmPathParameter]),
    ];

    /// <summary>Plain, non-interactive, English output; no telemetry; no MSBuild nodes left running after the build.</summary>
    private static readonly Dictionary<string, string> DotnetEnvironment = new()
    {
        ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1",
        ["DOTNET_NOLOGO"] = "1",
        ["DOTNET_SKIP_FIRST_TIME_EXPERIENCE"] = "1",
        ["DOTNET_CLI_UI_LANGUAGE"] = "en",
        ["MSBUILDDISABLENODEREUSE"] = "1",
        ["MSBUILDTERMINALLOGGER"] = "off",
        ["NO_COLOR"] = "1",
    };

    private static readonly Dictionary<string, string> NpmEnvironment = new()
    {
        ["CI"] = "true",
        ["NO_COLOR"] = "1",
        ["npm_config_fund"] = "false",
        ["npm_config_audit"] = "false",
        ["npm_config_update_notifier"] = "false",
    };

    public IReadOnlyList<ToolDefinition> GetTools() => Definitions;

    public async Task<ToolPreview> PreviewAsync(ToolInvocation invocation, ToolExecutionContext context, CancellationToken ct)
    {
        var workspace = await workspaces.GetOwnedAsync(context.UserId, context.WorkspaceId, ct);
        var plan = Plan(invocation.Name, invocation.Arguments, workspace);
        var diff = await runDiffs.GetRunDiffAsync(context.RunId, workspace, ct);
        return new ToolPreview($"Run {plan.Display}", diff, TrustWarning);
    }

    public async Task<ToolResult> ExecuteAsync(ToolInvocation invocation, ToolExecutionContext context, CancellationToken ct)
    {
        var workspace = await workspaces.GetOwnedAsync(context.UserId, context.WorkspaceId, ct);
        var plan = Plan(invocation.Name, invocation.Arguments, workspace);
        var timeout = TimeSpan.FromMinutes(Math.Max(1, options.Value.CommandTimeoutMinutes));
        var environment = plan.Executable == "dotnet" ? DotnetEnvironment : NpmEnvironment;
        var isolated = UsesContainers(options.Value);
        var containerName = isolated ? "gca-" + Guid.NewGuid().ToString("N")[..16] : null;
        var spec = isolated
            ? ContainerSpec(plan, workspace.RootPath, environment, containerName!, options.Value.Container)
            : new ProcessSpec(plan.Executable, plan.Arguments, plan.WorkingDirectory) { Environment = environment };
        spec = spec with { Timeout = timeout };

        ProcessResult result;
        try
        {
            result = await processes.RunAsync(spec, ct);
        }
        catch (ProcessStartException)
        {
            throw new ToolException(isolated
                ? "Docker is not installed or not running, but Agent:CommandIsolation is set to Docker."
                : $"'{plan.Executable}' is not installed or not on the PATH of the machine running the API.");
        }
        finally
        {
            if (containerName is not null)
            {
                // Stopping the docker CLI does not stop the container: remove it explicitly (no-op if it already exited).
                await RemoveContainerAsync(containerName);
            }
        }

        var display = isolated ? plan.Display + " (in a container)" : plan.Display;
        var (text, data, failed) = CommandOutput.Format(display, result, workspace.RootPath, timeout, isolated ? ContainerRoot : null);
        return new ToolResult(text, data)
        {
            IsFailure = failed,
            LogMessage = result.TimedOut ? "timed out" : $"exit code {result.ExitCode}",
        };
    }

    /// <summary>Where the workspace is mounted inside the container.</summary>
    public const string ContainerRoot = "/workspace";

    public static bool UsesContainers(AgentOptions agent) =>
        string.Equals(agent.CommandIsolation, "Docker", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Wraps a command in <c>docker run</c> (Phase 7, optional isolation): only the workspace folder is mounted,
    /// all Linux capabilities are dropped, privileges cannot be raised, and memory and CPU are limited.
    /// </summary>
    public static ProcessSpec ContainerSpec(
        CommandPlan plan, string workspaceRoot, IReadOnlyDictionary<string, string> environment, string containerName, ContainerOptions container)
    {
        var relative = Path.GetRelativePath(workspaceRoot, plan.WorkingDirectory).Replace('\\', '/');
        var workDir = relative is "." or "" ? ContainerRoot : ContainerRoot + "/" + relative;
        var dotnet = plan.Executable == "dotnet";
        var arguments = new List<string>
        {
            "run", "--rm", "--name", containerName,
            "--network", container.Network,
            "--memory", container.Memory,
            "--cpus", container.Cpus,
            "--cap-drop", "ALL",
            "--security-opt", "no-new-privileges",
            "--volume", $"{workspaceRoot}:{ContainerRoot}",
            "--workdir", workDir,
        };
        if (dotnet && !string.IsNullOrWhiteSpace(container.NuGetCacheVolume))
        {
            arguments.AddRange(["--volume", $"{container.NuGetCacheVolume}:/root/.nuget/packages"]);
        }

        foreach (var (key, value) in environment)
        {
            arguments.AddRange(["--env", $"{key}={value}"]);
        }

        arguments.Add(dotnet ? container.DotnetImage : container.NodeImage);
        arguments.Add(plan.Executable);
        arguments.AddRange(plan.Arguments);
        return new ProcessSpec("docker", arguments, plan.WorkingDirectory);
    }

    private async Task RemoveContainerAsync(string name)
    {
        try
        {
            await processes.RunAsync(
                new ProcessSpec("docker", ["rm", "--force", name], Path.GetTempPath()) { Timeout = TimeSpan.FromSeconds(30) },
                CancellationToken.None);
        }
        catch (ProcessStartException)
        {
            // Docker is gone; nothing to clean up.
        }
    }

    /// <summary>Builds the fixed command for a call. Throws <see cref="ToolException"/> or <see cref="PathAccessDeniedException"/>.</summary>
    public CommandPlan Plan(string tool, JsonObject args, Workspace workspace)
    {
        var root = workspace.RootPath;
        switch (tool)
        {
            case "dotnet_build":
            {
                List<string> a = ["build", .. Project(args, workspace)];
                a.AddRange(["-c", Configuration(args)]);
                AddFlag(a, args, "no_restore", "--no-restore");
                a.Add("-nologo");
                return Dotnet(a, root);
            }

            case "dotnet_test":
            {
                List<string> a = ["test", .. Project(args, workspace)];
                a.AddRange(["-c", Configuration(args)]);
                AddFlag(a, args, "no_build", "--no-build");
                AddFlag(a, args, "no_restore", "--no-restore");
                if (args.OptionalString("filter") is { } filter)
                {
                    a.AddRange(["--filter", Filter(filter)]);
                }

                return Dotnet(a, root);
            }

            case "dotnet_restore":
                return Dotnet(["restore", .. Project(args, workspace)], root);

            case "dotnet_format":
            {
                List<string> a = ["format", .. Project(args, workspace)];
                AddFlag(a, args, "verify_no_changes", "--verify-no-changes");
                return Dotnet(a, root);
            }

            case "npm_ci":
                return Npm(["ci", "--ignore-scripts"], args, workspace);
            case "npm_install":
                return Npm(["install", "--ignore-scripts"], args, workspace);
            case "npm_build":
                return Npm(["run", "build"], args, workspace);
            case "npm_test":
                return Npm(["test", "--", "--watch=false"], args, workspace);
            default:
                throw new ToolException($"Unknown command tool '{tool}'.");
        }
    }

    private static CommandPlan Dotnet(List<string> arguments, string root) =>
        new("dotnet", arguments, root, "dotnet " + string.Join(' ', arguments.Select(Quote)));

    private CommandPlan Npm(string[] arguments, JsonObject args, Workspace workspace)
    {
        var folder = guard.Resolve(workspace.RootPath, workspace.ExcludedDirectories, args.OptionalString("path"), PathAccess.Browse);
        if (!fileSystem.DirectoryExists(folder.FullPath))
        {
            throw new ToolException($"The folder '{folder.RelativePath}' does not exist.");
        }

        if (!fileSystem.FileExists(Path.Combine(folder.FullPath, "package.json")))
        {
            throw new ToolException($"There is no package.json in '{(folder.RelativePath.Length == 0 ? "." : folder.RelativePath)}'.");
        }

        var where = folder.RelativePath.Length == 0 ? string.Empty : $" (in {folder.RelativePath})";
        return new CommandPlan("npm", arguments, folder.FullPath, "npm " + string.Join(' ', arguments) + where);
    }

    /// <summary>The optional project argument: an existing project, solution or folder inside the workspace.</summary>
    private string[] Project(JsonObject args, Workspace workspace)
    {
        var value = args.OptionalString("project");
        if (string.IsNullOrWhiteSpace(value))
        {
            return [];
        }

        var target = guard.Resolve(workspace.RootPath, workspace.ExcludedDirectories, value, PathAccess.Browse);
        if (target.RelativePath.Length == 0)
        {
            return [];
        }

        if (fileSystem.DirectoryExists(target.FullPath))
        {
            return [target.RelativePath];
        }

        if (!ProjectExtensions.Contains(Path.GetExtension(target.RelativePath), StringComparer.OrdinalIgnoreCase))
        {
            throw new ToolException($"'{value}' is not a project or solution file ({string.Join(", ", ProjectExtensions)}) or a folder.");
        }

        if (!fileSystem.FileExists(target.FullPath))
        {
            throw new ToolException($"The file '{target.RelativePath}' does not exist.");
        }

        // Relative and starting with a name (never '-'), so it cannot be read as an option.
        return [target.RelativePath];
    }

    private static string Configuration(JsonObject args) =>
        args.OptionalString("configuration") switch
        {
            null or "" => "Debug",
            var c when c.Equals("Debug", StringComparison.OrdinalIgnoreCase) => "Debug",
            var c when c.Equals("Release", StringComparison.OrdinalIgnoreCase) => "Release",
            var c => throw new ToolException($"Configuration must be Debug or Release, not '{c}'."),
        };

    /// <summary>Test filters may use names, operators and wildcards only; they cannot start like an option.</summary>
    internal static string Filter(string filter)
    {
        var trimmed = filter.Trim();
        if (trimmed.Length is 0 or > 500 || trimmed.StartsWith('-') || !FilterPattern().IsMatch(trimmed))
        {
            throw new ToolException(
                "The test filter may contain letters, digits, spaces and . _ = ~ ! & | ( ) , : * < > / only, " +
                "must not start with '-', and must be at most 500 characters.");
        }

        return trimmed;
    }

    private static void AddFlag(List<string> arguments, JsonObject args, string name, string flag)
    {
        if (args.OptionalBool(name))
        {
            arguments.Add(flag);
        }
    }

    private static string Quote(string argument) => argument.Contains(' ', StringComparison.Ordinal) ? $"\"{argument}\"" : argument;

    [GeneratedRegex(@"^[A-Za-z0-9 ._=~!&|(),:*<>/]+$", RegexOptions.CultureInvariant)]
    private static partial Regex FilterPattern();
}
