namespace GeminiCodingAgent.Application.Features.Agent.Tools;

/// <summary>All tools from all providers. Names must be unique; a clash fails at startup.</summary>
public sealed class ToolRegistry
{
    private readonly Dictionary<string, (IToolProvider Provider, ToolDefinition Definition)> _tools = new(StringComparer.Ordinal);

    public ToolRegistry(IEnumerable<IToolProvider> providers)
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
