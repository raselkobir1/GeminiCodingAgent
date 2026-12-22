using GeminiCodingAgent.Application.Features.Agent.Tools.Mcp;
using GeminiCodingAgent.Application.Features.Workspaces;
using GeminiCodingAgent.Domain.Enums;

namespace GeminiCodingAgent.Application.Features.Agent.Tools;

/// <summary>
/// All tools the agent can use, by name. When the MCP server is available, read and command tools it offers
/// run there (spec §10); write tools stay in the API because their change sets and undo live in the database.
/// The definitions (names, arguments, risk) are always the built-in ones, so the orchestrator does not change.
/// </summary>
public sealed class ToolRegistry
{
    private readonly Dictionary<string, (IToolProvider Provider, ToolDefinition Definition)> _tools = new(StringComparer.Ordinal);

    public ToolRegistry(IEnumerable<IToolProvider> providers, IMcpToolHost? mcp = null, WorkspaceManager? workspaces = null)
    {
        foreach (var provider in providers)
        {
            foreach (var definition in provider.GetTools())
            {
                if (!_tools.TryAdd(definition.Name, (provider, definition)))
                {
                    throw new InvalidOperationException($"Two tool providers define the tool '{definition.Name}'.");
                }
            }
        }

        if (mcp?.GetCatalog() is not { } catalog || workspaces is null)
        {
            return;
        }

        foreach (var info in catalog)
        {
            if (_tools.TryGetValue(info.Name, out var builtIn))
            {
                if (builtIn.Definition.Risk is ToolRiskLevel.Read or ToolRiskLevel.Execute)
                {
                    _tools[info.Name] = (new McpToolProvider(mcp, workspaces, builtIn.Provider), builtIn.Definition);
                }
            }
            else if (McpToolProvider.ToDefinition(info) is { } definition)
            {
                _tools[info.Name] = (new McpToolProvider(mcp, workspaces, local: null), definition);
            }
        }
    }

    public IReadOnlyList<ToolDefinition> Definitions => [.. _tools.Values.Select(t => t.Definition).OrderBy(d => d.Name, StringComparer.Ordinal)];

    public bool TryGet(string name, out IToolProvider provider, out ToolDefinition definition)
    {
        if (_tools.TryGetValue(name, out var tool))
        {
            (provider, definition) = tool;
            return true;
        }

        (provider, definition) = (null!, null!);
        return false;
    }
}
