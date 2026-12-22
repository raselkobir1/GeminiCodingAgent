using System.Text.Json.Nodes;
using GeminiCodingAgent.Domain.Enums;

namespace GeminiCodingAgent.Application.Features.Agent.Tools;

/// <summary>One argument of a tool. Types: string, integer, boolean.</summary>
public sealed record ToolParameter(string Name, string Type, string Description, bool Required = true);

/// <summary>A tool the agent can call. The same names are used by the MCP server (Phase 5).</summary>
public sealed record ToolDefinition(string Name, string Description, ToolRiskLevel Risk, IReadOnlyList<ToolParameter> Parameters)
{
    /// <summary>JSON schema of the arguments (an object with typed properties).</summary>
    public string ParametersSchema()
    {
        var properties = new JsonObject();
        foreach (var p in Parameters)
        {
            properties[p.Name] = new JsonObject { ["type"] = p.Type, ["description"] = p.Description };
        }

        var schema = new JsonObject { ["type"] = "object", ["properties"] = properties };
        var required = Parameters.Where(p => p.Required).Select(p => (JsonNode)JsonValue.Create(p.Name)!).ToArray();
        if (required.Length > 0)
        {
            schema["required"] = new JsonArray(required);
        }

        return schema.ToJsonString();
    }
}

/// <summary>Who is calling a tool, and in which workspace.</summary>
public sealed record ToolExecutionContext(Guid UserId, Guid WorkspaceId, Guid RunId);

/// <summary>A validated tool call.</summary>
public sealed record ToolInvocation(string CallId, string Name, JsonObject Arguments);

/// <summary>
/// The result of a tool that ran. <see cref="Output"/> goes to the model (truncated if long);
/// <see cref="Data"/> is extra detail for the UI (for example a diff).
/// </summary>
public sealed record ToolResult(string Output, JsonObject? Data = null)
{
    /// <summary>The tool ran but reported failure (for example a build with errors). The output still goes to the model.</summary>
    public bool IsFailure { get; init; }

    /// <summary>A short line for the audit log (for example the exit code).</summary>
    public string? LogMessage { get; init; }
}

/// <summary>What the user is asked to approve. <see cref="Warning"/> is shown prominently (spec §13.4).</summary>
public sealed record ToolPreview(string Summary, string? Diff, string? Warning = null);

/// <summary>A tool failure the model should see and can react to (for example "old_text not found").</summary>
public sealed class ToolException(string message) : Exception(message);

public interface IToolProvider
{
    IReadOnlyList<ToolDefinition> GetTools();

    /// <summary>Describes a call for the approval dialog. Throws <see cref="ToolException"/> when the call cannot work.</summary>
    Task<ToolPreview> PreviewAsync(ToolInvocation invocation, ToolExecutionContext context, CancellationToken cancellationToken);

    Task<ToolResult> ExecuteAsync(ToolInvocation invocation, ToolExecutionContext context, CancellationToken cancellationToken);
}

/// <summary>Reads typed arguments. Types were already checked against the definition.</summary>
public static class ToolArguments
{
    public static string RequireString(this JsonObject args, string name) =>
        args.OptionalString(name) ?? throw new ToolException($"Missing argument '{name}'.");

    public static string? OptionalString(this JsonObject args, string name) =>
        args[name] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    public static int? OptionalInt(this JsonObject args, string name) =>
        args[name] is JsonValue v && v.TryGetValue<double>(out var d) ? (int)Math.Clamp(d, int.MinValue, int.MaxValue) : null;

    public static bool OptionalBool(this JsonObject args, string name) =>
        args[name] is JsonValue v && v.TryGetValue<bool>(out var b) && b;

    /// <summary>Checks required arguments and types. Returns an error message, or null when valid.</summary>
    public static string? Validate(ToolDefinition definition, JsonObject args)
    {
        foreach (var p in definition.Parameters)
        {
            var value = args[p.Name];
            if (value is null)
            {
                if (p.Required)
                {
                    return $"Missing required argument '{p.Name}'.";
                }

                continue;
            }

            var ok = p.Type switch
            {
                "string" => value is JsonValue s && s.TryGetValue<string>(out _),
                "integer" => value is JsonValue i && i.TryGetValue<double>(out var d) && d == Math.Floor(d),
                "boolean" => value is JsonValue b && b.TryGetValue<bool>(out _),
                _ => false,
            };
            if (!ok)
            {
                return $"Argument '{p.Name}' must be a {p.Type}.";
            }
        }

        var unknown = args.Select(a => a.Key).Except(definition.Parameters.Select(p => p.Name)).FirstOrDefault();
        return unknown is null ? null : $"Unknown argument '{unknown}'.";
    }
}
