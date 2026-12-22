using GeminiCodingAgent.Application.Features.Agent.Tools.Mcp;

namespace GeminiCodingAgent.McpServer;

/// <summary>Command line of the MCP server. The workspace is fixed at startup; clients cannot change it.</summary>
public sealed record ServerArguments(string Root, IReadOnlyList<string> Exclusions, Guid UserId, bool AllowCommands, bool AllowWrites)
{
    public const string Usage = """
        Usage: GeminiCodingAgent.McpServer --root <workspace folder> [options]

        Serves the coding-agent tools for one workspace over MCP (stdio).
        By default only the read-only tools are offered.

          --root <path>          Workspace folder (required, full path).
          --exclude <name>       Extra folder name to exclude (repeatable).
          --allow-commands       Also offer the build, test and npm tools.
          --allow-writes         Also offer create_file, edit_file and write_file (no undo outside the app).
          --user-id <guid>       User the calls run for (set by the app).
          --workspace-id <guid>  Accepted for logging; the root decides the workspace.
        """;

    public static ServerArguments Parse(IReadOnlyList<string> args)
    {
        string? root = null;
        var exclusions = new List<string>();
        var userId = Guid.Empty;
        bool commands = false, writes = false;
        for (var i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case McpWire.CliRoot:
                    root = Value(args, ref i);
                    break;
                case McpWire.CliExclude:
                    exclusions.Add(Value(args, ref i));
                    break;
                case McpWire.CliUserId:
                    userId = Guid.TryParse(Value(args, ref i), out var id) ? id : throw new ArgumentException("--user-id must be a GUID.");
                    break;
                case McpWire.CliWorkspaceId:
                    _ = Value(args, ref i);
                    break;
                case McpWire.CliAllowCommands:
                    commands = true;
                    break;
                case McpWire.CliAllowWrites:
                    writes = true;
                    break;
                default:
                    throw new ArgumentException($"Unknown option '{args[i]}'.");
            }
        }

        return new ServerArguments(root ?? throw new ArgumentException("--root is required."), exclusions, userId, commands, writes);
    }

    private static string Value(IReadOnlyList<string> args, ref int i) =>
        ++i < args.Count && !args[i].StartsWith("--", StringComparison.Ordinal)
            ? args[i]
            : throw new ArgumentException($"{args[i - 1]} needs a value.");
}
