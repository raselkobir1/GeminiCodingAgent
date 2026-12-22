using System.Text.Json;
using System.Text.Json.Nodes;
using GeminiCodingAgent.Application.Common;
using GeminiCodingAgent.Application.Features.Agent.Tools;
using GeminiCodingAgent.Application.Features.Agent.Tools.Mcp;
using GeminiCodingAgent.Domain.Entities;
using GeminiCodingAgent.Domain.Enums;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;

namespace GeminiCodingAgent.McpServer;

/// <summary>
/// Lists and runs the workspace tools. It does not trust the client: unknown tools and tools not enabled
/// on the command line are refused, arguments are checked against the tool definition, and every tool
/// applies PathGuard and the command rules itself.
/// </summary>
internal sealed class WorkspaceToolServer(ServerArguments arguments, Workspace workspace)
{
    public bool IsOffered(ToolDefinition definition) => definition.Risk switch
    {
        ToolRiskLevel.Read => true,
        ToolRiskLevel.Execute => arguments.AllowCommands,
        ToolRiskLevel.Write or ToolRiskLevel.Overwrite => arguments.AllowWrites,
        _ => false,
    };

    public ListToolsResult List(IServiceProvider services) => new()
    {
        Tools = [.. Definitions(services).Select(d => new Tool
        {
            Name = d.Name,
            Description = d.Description,
            InputSchema = JsonDocument.Parse(d.ParametersSchema()).RootElement.Clone(),
            Annotations = new ToolAnnotations
            {
                ReadOnlyHint = d.Risk == ToolRiskLevel.Read,
                DestructiveHint = d.Risk is ToolRiskLevel.Overwrite or ToolRiskLevel.Execute,
                OpenWorldHint = false,
            },
        })],
    };

    public async ValueTask<CallToolResult> CallAsync(IServiceProvider services, CallToolRequestParams request, CancellationToken ct)
    {
        var logger = services.GetRequiredService<ILogger<WorkspaceToolServer>>();
        var match = Definitions(services).FirstOrDefault(d => d.Name == request.Name);
        if (match is null)
        {
            return Error($"Unknown or disabled tool '{request.Name}'.", McpWire.ToolError());
        }

        var args = new JsonObject();
        foreach (var (name, value) in request.Arguments ?? new Dictionary<string, JsonElement>())
        {
            args[name] = JsonNode.Parse(value.GetRawText());
        }

        if (ToolArguments.Validate(match, args) is { } invalid)
        {
            return Error(invalid, McpWire.ToolError());
        }

        var provider = services.GetServices<IToolProvider>().First(p => p.GetTools().Any(t => t.Name == match.Name));
        var context = new ToolExecutionContext(workspace.UserId, workspace.Id, RunId: Guid.Empty);
        try
        {
            var result = await provider.ExecuteAsync(new ToolInvocation(request.Name, request.Name, args), context, ct);
            return new CallToolResult
            {
                Content = [new TextContentBlock { Text = result.Output }],
                StructuredContent = JsonSerializer.SerializeToElement(McpWire.Success(result)),
                IsError = false,
            };
        }
        catch (PathAccessDeniedException ex)
        {
            logger.LogWarning("Blocked {Tool}: {Reason}", request.Name, ex.Reason);
            return Error(McpWire.BlockedPrefix + ex.Message, McpWire.Blocked(ex));
        }
        catch (Exception ex) when (ex is ToolException or AppException)
        {
            return Error(ex.Message, McpWire.ToolError());
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Tool {Tool} failed", request.Name);
            return Error("The tool failed unexpectedly.", McpWire.ToolError());
        }
    }

    private IEnumerable<ToolDefinition> Definitions(IServiceProvider services) =>
        services.GetServices<IToolProvider>().SelectMany(p => p.GetTools()).Where(IsOffered);

    private static CallToolResult Error(string message, JsonObject structured) => new()
    {
        Content = [new TextContentBlock { Text = message }],
        StructuredContent = JsonSerializer.SerializeToElement(structured),
        IsError = true,
    };
}
