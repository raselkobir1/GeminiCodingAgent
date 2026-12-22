using System.Text.Json.Nodes;
using GeminiCodingAgent.Application.Features.Workspaces;
using GeminiCodingAgent.Domain.Entities;
using GeminiCodingAgent.Domain.Enums;

namespace GeminiCodingAgent.Application.Features.Agent.Tools.Mcp;

/// <summary>A tool offered by the MCP server: its name, description and JSON input schema.</summary>
public sealed record McpToolInfo(string Name, string? Description, string InputSchemaJson);

/// <summary>Connects to the local MCP server (one process per workspace, spec §10).</summary>
public interface IMcpToolHost
{
    /// <summary>
    /// The tools the server offers, or null when MCP is turned off or the server could not be started;
    /// then the same tools run inside the API.
    /// </summary>
    IReadOnlyList<McpToolInfo>? GetCatalog();

    /// <summary>Calls a tool in the workspace's server. Throws like the in-process tool would.</summary>
    Task<ToolResult> CallAsync(Workspace workspace, Guid userId, string tool, JsonObject arguments, CancellationToken ct);
}

/// <summary>
/// Runs a tool through the MCP server. Ownership of the workspace, argument validation, policies, approvals
/// and the preview stay in the backend (the preview comes from the matching in-process tool); the server
/// applies the path, secret and command rules again (defense in depth).
/// </summary>
public sealed class McpToolProvider(IMcpToolHost host, WorkspaceManager workspaces, IToolProvider? local) : IToolProvider
{
    public const string ViaKey = "via";
    public const string ViaMcp = "mcp";

    public IReadOnlyList<ToolDefinition> GetTools() => [];

    public Task<ToolPreview> PreviewAsync(ToolInvocation invocation, ToolExecutionContext context, CancellationToken ct) =>
        local?.PreviewAsync(invocation, context, ct)
        ?? Task.FromResult(new ToolPreview($"Run the MCP tool {invocation.Name}", null,
            "This tool comes from the MCP server and is not one of the built-in tools. Check its arguments before approving."));

    public async Task<ToolResult> ExecuteAsync(ToolInvocation invocation, ToolExecutionContext context, CancellationToken ct)
    {
        var workspace = await workspaces.GetOwnedAsync(context.UserId, context.WorkspaceId, ct);
        var result = await host.CallAsync(workspace, context.UserId, invocation.Name, invocation.Arguments, ct);
        var data = result.Data ?? [];
        data[ViaKey] = ViaMcp;
        return result with { Data = data };
    }

    /// <summary>
    /// A definition for a server tool the backend does not know. It gets the Execute risk, so it needs
    /// approval by default. Returns null when its schema uses types the agent cannot pass.
    /// </summary>
    public static ToolDefinition? ToDefinition(McpToolInfo info)
    {
        JsonObject schema;
        try
        {
            schema = JsonNode.Parse(info.InputSchemaJson) as JsonObject ?? [];
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }

        var required = (schema["required"] as JsonArray)?.Select(n => (string?)n).ToHashSet(StringComparer.Ordinal) ?? [];
        var parameters = new List<ToolParameter>();
        foreach (var (name, node) in schema["properties"] as JsonObject ?? [])
        {
            var type = (string?)node?["type"];
            if (type is not ("string" or "integer" or "boolean"))
            {
                return null;
            }

            parameters.Add(new ToolParameter(name, type, (string?)node?["description"] ?? string.Empty, required.Contains(name)));
        }

        return new ToolDefinition(info.Name, info.Description ?? info.Name, ToolRiskLevel.Execute, parameters);
    }
}
