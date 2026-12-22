using System.Text.Json.Nodes;
using GeminiCodingAgent.Application.Common;

namespace GeminiCodingAgent.Application.Features.Agent.Tools.Mcp;

/// <summary>
/// How a tool result travels between the MCP server and the backend. The text content is what the model
/// reads; the structured content keeps what MCP has no field for: UI data, the failure flag, the audit log
/// line, and whether an error was a blocked path (so the backend records it as Blocked, not Failed).
/// </summary>
public static class McpWire
{
    public const string DataKey = "data";
    public const string FailureKey = "isFailure";
    public const string LogKey = "logMessage";
    public const string ErrorKindKey = "errorKind";
    public const string DenialReasonKey = "denialReason";

    public const string ErrorKindBlocked = "blocked";
    public const string ErrorKindTool = "tool";

    /// <summary>Arguments the backend adds to every call so the server knows the workspace and user (spec §10).</summary>
    public const string CliRoot = "--root";
    public const string CliExclude = "--exclude";
    public const string CliUserId = "--user-id";
    public const string CliWorkspaceId = "--workspace-id";
    public const string CliAllowCommands = "--allow-commands";
    public const string CliAllowWrites = "--allow-writes";

    public static JsonObject Success(ToolResult result) => new()
    {
        [DataKey] = result.Data?.DeepClone(),
        [FailureKey] = result.IsFailure,
        [LogKey] = result.LogMessage,
    };

    public static JsonObject Blocked(PathAccessDeniedException ex) => new()
    {
        [ErrorKindKey] = ErrorKindBlocked,
        [DenialReasonKey] = ex.Reason.ToString(),
    };

    public static JsonObject ToolError() => new() { [ErrorKindKey] = ErrorKindTool };

    /// <summary>Turns an MCP call result back into a <see cref="ToolResult"/>, or throws the same exception the in-process tool would.</summary>
    public static ToolResult ToResult(string text, bool isError, JsonObject? structured)
    {
        if (isError)
        {
            if ((string?)structured?[ErrorKindKey] == ErrorKindBlocked)
            {
                var reason = Enum.TryParse<PathDenialReason>((string?)structured[DenialReasonKey], out var r) ? r : PathDenialReason.InvalidPath;
                throw new PathAccessDeniedException(reason, StripBlockedPrefix(text));
            }

            throw new ToolException(text.Length == 0 ? "The tool failed." : text);
        }

        return new ToolResult(text, structured?[DataKey] as JsonObject)
        {
            IsFailure = (bool?)structured?[FailureKey] ?? false,
            LogMessage = (string?)structured?[LogKey],
        };
    }

    public const string BlockedPrefix = "Access blocked: ";

    private static string StripBlockedPrefix(string text) =>
        text.StartsWith(BlockedPrefix, StringComparison.Ordinal) ? text[BlockedPrefix.Length..] : text;
}
